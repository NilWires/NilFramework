// Numeric base-library members that are lowered to inline LLVM instructions or to the runtime's math functions: the
// BitConverter bit reinterpretation methods (DoubleToInt64Bits and its relatives), BitConverter.ToString(byte[]),
// IsNaN, IsInfinity and IsFinite on Double and Single, and the Math and MathF members Abs, Min, Max, Round, Truncate,
// Floor, Ceiling, Exp, Log, Sqrt and Pow.
//
// Intrinsic (Sequences.cs) calls NumericIntrinsic and NumericBitcastDefinition to recognise a call. The method
// emitter (LlvmEmitter.cs) calls EmitNumericIntrinsic to write the inline code of the intrinsics whose Special tag
// starts with "numeric_".
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Handles a call to a System.BitConverter method that is a method definition in the compiled metadata,
    /// as opposed to a member reference. Returns the bitcast intrinsic for the four reinterpretation methods and null
    /// otherwise.</summary>
    private RuntimeIntrinsic? NumericBitcastDefinition(MethodDefinitionHandle handle)
    {
        var method = metadata.GetMethodDefinition(handle);
        var owner = metadata.GetTypeDefinition(method.GetDeclaringType());
        if (metadata.GetString(owner.Namespace) != "System" || metadata.GetString(owner.Name) != "BitConverter")
            return null;
        var signature = method.DecodeSignature(signatures, null);
        var parameters = signature.ParameterTypes.ToArray();
        return signature.Header.IsInstance
            ? null
            : NumericBitcast(metadata.GetString(method.Name), parameters, signature.ReturnType);
    }

    /// <summary>Returns the "numeric_bitcast" intrinsic when the name and signature are those of DoubleToInt64Bits,
    /// Int64BitsToDouble, SingleToInt32Bits or Int32BitsToSingle, and null otherwise. The lowering is one LLVM
    /// bitcast between the floating-point type and the integer type of the same width.</summary>
    private static RuntimeIntrinsic? NumericBitcast(string name, CliType[] parameters, CliType result)
    {
        if (
            parameters.Length == 1
            && (
                (name == "DoubleToInt64Bits" && parameters[0] == CliType.Double && result == CliType.Int64)
                || (name == "Int64BitsToDouble" && parameters[0] == CliType.Int64 && result == CliType.Double)
                || (name == "SingleToInt32Bits" && parameters[0] == CliType.Single && result == CliType.Int32)
                || (name == "Int32BitsToSingle" && parameters[0] == CliType.Int32 && result == CliType.Single)
            )
        )
            return new("", parameters, result, Special: "numeric_bitcast");
        return null;
    }

    /// <summary>Recognises a static member of System.Math, MathF, Double, Single or BitConverter that has a numeric
    /// lowering. Returns null for any other member.</summary>
    /// <param name="member">The member reference named by the call instruction.</param>
    private RuntimeIntrinsic? NumericIntrinsic(MemberReference member)
    {
        if (member.Parent.Kind != HandleKind.TypeReference)
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(owner.Namespace) != "System")
            return null;
        string typeName = metadata.GetString(owner.Name),
            name = metadata.GetString(member.Name);
        if (typeName is not ("Math" or "MathF" or "Double" or "Single" or "BitConverter"))
            return null;
        var signature = member.DecodeMethodSignature(signatures, null);
        var parameterTypes = signature.ParameterTypes.ToArray();
        if (signature.Header.IsInstance)
            return null;
        // BitConverter.ToString(byte[]), (byte[], int) and (byte[], int, int): redirected to the framework's C#
        // helper ByteFormatting.ToString with the same parameters.
        if (
            typeName == "BitConverter"
            && name == "ToString"
            && signature.ReturnType == CliType.String
            && parameterTypes.Length is >= 1 and <= 3
            && parameterTypes[0].Kind == TypeKind.Array
            && parameterTypes[0].Element == CliType.Byte
            && parameterTypes.Skip(1).All(parameterType => parameterType == CliType.Int32)
        )
        {
            var helper = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
                TypeName(typeHandle) == "NilFramework.CompilerServices.ByteFormatting"
            );
            if (helper.IsNil)
                throw new CompilationException("BitConverter.ToString requires the framework byte-formatting profile");
            var matches = metadata
                .GetTypeDefinition(helper)
                .GetMethods()
                .Where(methodHandle =>
                {
                    var method = metadata.GetMethodDefinition(methodHandle);
                    var actual = method.DecodeSignature(signatures, null);
                    return metadata.GetString(method.Name) == "ToString"
                        && !actual.Header.IsInstance
                        && actual.ReturnType == signature.ReturnType
                        && actual.ParameterTypes.SequenceEqual(parameterTypes);
                })
                .ToArray();
            if (matches.Length != 1)
                throw new CompilationException("Invalid byte-formatting helper contract");
            return new(Discover(matches[0]).Symbol, parameterTypes, signature.ReturnType, Special: "string_algorithm");
        }
        // BitConverter bit reinterpretation.
        if (typeName == "BitConverter" && NumericBitcast(name, parameterTypes, signature.ReturnType) is { } bitcast)
            return bitcast;
        // IsNaN, IsInfinity and IsFinite on Double and Single: inline tests written by EmitNumericIntrinsic.
        if (
            typeName is "Double" or "Single"
            && parameterTypes.Length == 1
            && parameterTypes[0].IsFloat
            && signature.ReturnType == CliType.Boolean
            && name is "IsNaN" or "IsInfinity" or "IsFinite"
        )
            return new("", parameterTypes, signature.ReturnType, Special: "numeric_" + name);
        if (typeName is "Math" or "MathF")
        {
            // Math.Exp, Log, Sqrt and Pow on doubles call the runtime functions ha_math_exp, ha_math_log,
            // ha_math_sqrt and ha_math_pow.
            if (
                typeName == "Math"
                && name is "Exp" or "Log" or "Sqrt"
                && parameterTypes.SequenceEqual(new[] { CliType.Double })
                && signature.ReturnType == CliType.Double
            )
                return new("ha_math_" + name.ToLowerInvariant(), parameterTypes, CliType.Double);
            if (
                typeName == "Math"
                && name == "Pow"
                && parameterTypes.SequenceEqual(new[] { CliType.Double, CliType.Double })
                && signature.ReturnType == CliType.Double
            )
                return new("ha_math_pow", parameterTypes, CliType.Double);
            // Round, Truncate, Floor and Ceiling of a double call the runtime as well.
            if (
                name == "Round"
                && parameterTypes.SequenceEqual(new[] { CliType.Double })
                && signature.ReturnType == CliType.Double
            )
                return new("ha_math_round", parameterTypes, CliType.Double);
            if (
                name is "Truncate" or "Floor" or "Ceiling"
                && parameterTypes.SequenceEqual(new[] { CliType.Double })
                && signature.ReturnType == CliType.Double
            )
                return new("ha_math_" + name.ToLowerInvariant(), parameterTypes, CliType.Double);
            // Abs of a float, double, Int32 or Int64 is lowered inline.
            if (
                name == "Abs"
                && parameterTypes.Length == 1
                && (
                    parameterTypes[0].IsFloat
                    || parameterTypes[0] == CliType.Int32
                    || parameterTypes[0] == CliType.Int64
                )
                && signature.ReturnType == parameterTypes[0]
            )
                return new("", parameterTypes, signature.ReturnType, Special: "numeric_abs");
            // Min and Max of two values of the same integer or floating-point type are lowered inline.
            if (
                name is "Min" or "Max"
                && parameterTypes.Length == 2
                && parameterTypes[0] == parameterTypes[1]
                && (parameterTypes[0].IsInteger || parameterTypes[0].IsFloat)
                && signature.ReturnType == parameterTypes[0]
            )
                return new("", parameterTypes, signature.ReturnType, Special: "numeric_" + name.ToLowerInvariant());
        }
        return null;
    }

    /// <summary>Writes the inline code of a "numeric_*" intrinsic.</summary>
    /// <param name="intrinsic">The intrinsic to lower.</param>
    /// <param name="values">The LLVM values of the arguments.</param>
    /// <param name="line">Appends one LLVM instruction to the current block.</param>
    /// <param name="fresh">Returns an unused LLVM value name, including the leading "%".</param>
    /// <param name="label">Starts a block with the given label.</param>
    /// <param name="failure">Returns the label of the block that raises the runtime exception of the given
    /// kind.</param>
    /// <returns>The LLVM value that holds the result, or null when the intrinsic is not lowered here. The tag
    /// "numeric_enum_compare" (Comparers.cs) is one that is not.</returns>
    private string? EmitNumericIntrinsic(
        RuntimeIntrinsic intrinsic,
        string[] values,
        Action<string> line,
        Func<string> fresh,
        Action<string> label,
        Func<int, string> failure
    )
    {
        if (!intrinsic.Special.StartsWith("numeric_") || intrinsic.Special == "numeric_enum_compare")
            return null;
        // The LLVM type of the first argument, the name of the result value and the first argument's type.
        string llvmType = intrinsic.Arguments[0].Llvm,
            result = fresh();
        var numberType = intrinsic.Arguments[0];
        // Bit reinterpretation.
        if (intrinsic.Special == "numeric_bitcast")
            line($"{result} = bitcast {llvmType} {values[0]} to {intrinsic.Result.Llvm}");
        // IsNaN, IsInfinity and IsFinite compute an i1 in 'condition', which is widened to Int32 at the end of the
        // branch.
        else if (intrinsic.Special is "numeric_IsNaN" or "numeric_IsInfinity" or "numeric_IsFinite")
        {
            string condition = fresh();
            // NaN is the only value that is unordered with itself.
            if (intrinsic.Special == "numeric_IsNaN")
                line($"{condition} = fcmp uno {llvmType} {values[0]}, {values[0]}");
            else
            {
                // The other two tests look at the IEEE 754 bit pattern. mask selects the exponent field
                // (0x7FF0000000000000 for double, 0x7F800000 for float). Every exponent bit set means infinity or
                // NaN.
                string bits = fresh(),
                    exponent = fresh(),
                    exponentAllOnes = fresh();
                int width = numberType.Bits;
                string mask = width == 64 ? "9218868437227405312" : "2139095040";
                line($"{bits} = bitcast {llvmType} {values[0]} to i{width}");
                line($"{exponent} = and i{width} {bits}, {mask}");
                line($"{exponentAllOnes} = icmp eq i{width} {exponent}, {mask}");
                // Finite: not every exponent bit is set.
                if (intrinsic.Special == "numeric_IsFinite")
                    line($"{condition} = xor i1 {exponentAllOnes}, true");
                else
                {
                    // Infinity: with the sign bit cleared (mask 0x7FFFFFFFFFFFFFFF or 0x7FFFFFFF) the pattern equals
                    // the exponent mask, so the fraction is zero.
                    string magnitude = fresh();
                    line($"{magnitude} = and i{width} {bits}, {(width == 64 ? "9223372036854775807" : "2147483647")}");
                    line($"{condition} = icmp eq i{width} {magnitude}, {mask}");
                }
            }
            line($"{result} = zext i1 {condition} to i32");
        }
        // Abs.
        else if (intrinsic.Special == "numeric_abs")
        {
            // Floating point: clear the sign bit (and with 0x7FFFFFFFFFFFFFFF or 0x7FFFFFFF).
            if (numberType.IsFloat)
            {
                string bits = fresh(),
                    positive = fresh();
                line($"{bits} = bitcast {llvmType} {values[0]} to i{numberType.Bits}");
                line(
                    $"{positive} = and i{numberType.Bits} {bits}, {(numberType.Bits == 64 ? "9223372036854775807" : "2147483647")}"
                );
                line($"{result} = bitcast i{numberType.Bits} {positive} to {llvmType}");
            }
            else
            {
                // Integer: the minimum value has no positive counterpart and raises OverflowException (kind 9).
                // Otherwise the result is the value or, when it is negative, its negation.
                string minimum = numberType.Bits == 64
                        ? long.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : int.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    bad = fresh();
                line($"{bad} = icmp eq {llvmType} {values[0]}, {minimum}");
                string next = "abs_ok_" + fresh()[1..];
                line($"br i1 {bad}, label %{failure(9)}, label %{next}");
                label(next);
                string negative = fresh(),
                    negated = fresh();
                line($"{negative} = icmp slt {llvmType} {values[0]}, 0");
                line($"{negated} = sub {llvmType} 0, {values[0]}");
                line($"{result} = select i1 {negative}, {llvmType} {negated}, {llvmType} {values[0]}");
            }
        }
        else
        {
            // Min and Max.
            bool min = intrinsic.Special == "numeric_min";
            string compare = fresh();
            // Integers: one comparison, signed or unsigned according to the type, and a select.
            if (!numberType.IsFloat)
            {
                bool unsigned =
                    numberType.Kind
                    is TypeKind.UInt32
                        or TypeKind.UInt64
                        or TypeKind.UInt16
                        or TypeKind.Byte
                        or TypeKind.NativeUInt;
                line(
                    $"{compare} = icmp {(unsigned ? "u" : "s")}{(min ? "lt" : "gt")} {llvmType} {values[0]}, {values[1]}"
                );
                line($"{result} = select i1 {compare}, {llvmType} {values[0]}, {llvmType} {values[1]}");
            }
            else
            {
                // Preserve NaN propagation and the sign of zero, without fast-math.
                // 'selected' is the choice made by an ordered comparison. When the first operand is NaN it is the
                // result; when only the second is NaN the ordered comparison is false and the second is selected.
                // When both operands are zero the result is built from the bit patterns: OR for Min keeps a negative
                // zero, AND for Max keeps a positive zero.
                string firstNan = fresh(),
                    selected = fresh(),
                    nanSelected = fresh(),
                    firstZero = fresh(),
                    secondZero = fresh(),
                    bothZero = fresh();
                line($"{compare} = fcmp o{(min ? "lt" : "gt")} {llvmType} {values[0]}, {values[1]}");
                line($"{selected} = select i1 {compare}, {llvmType} {values[0]}, {llvmType} {values[1]}");
                line($"{firstNan} = fcmp uno {llvmType} {values[0]}, {values[0]}");
                line($"{nanSelected} = select i1 {firstNan}, {llvmType} {values[0]}, {llvmType} {selected}");
                line($"{firstZero} = fcmp oeq {llvmType} {values[0]}, 0.000000e+00");
                line($"{secondZero} = fcmp oeq {llvmType} {values[1]}, 0.000000e+00");
                line($"{bothZero} = and i1 {firstZero}, {secondZero}");
                string firstBits = fresh(),
                    secondBits = fresh(),
                    bits = fresh(),
                    zero = fresh();
                line($"{firstBits} = bitcast {llvmType} {values[0]} to i{numberType.Bits}");
                line($"{secondBits} = bitcast {llvmType} {values[1]} to i{numberType.Bits}");
                line($"{bits} = {(min ? "or" : "and")} i{numberType.Bits} {firstBits}, {secondBits}");
                line($"{zero} = bitcast i{numberType.Bits} {bits} to {llvmType}");
                line($"{result} = select i1 {bothZero}, {llvmType} {zero}, {llvmType} {nanSelected}");
            }
        }
        return result;
    }
}
