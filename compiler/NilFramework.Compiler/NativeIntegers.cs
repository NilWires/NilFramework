// Support for System.IntPtr and System.UIntPtr (nint and nuint) and for the sizeof instruction.
//
// NativeIntegerConstant turns sizeof of a scalar type and loads of IntPtr.Zero and UIntPtr.Zero into constants; it is
// used by IlVerifier.cs, AotCompiler.cs and LlvmEmitter.cs. NativeIntegerIntrinsic recognises the members of IntPtr
// and UIntPtr that are supported (Size, MinValue, MaxValue, the constructors from an integer, ToInt32, ToInt64,
// ToUInt32, ToUInt64, ToString, GetHashCode and Equals) and is called from Intrinsic (Sequences.cs).
// EmitNativeIntegerIntrinsic writes their inline LLVM code and is called from the method emitter (LlvmEmitter.cs).
//
// A native integer has pointerBits bits, the pointer size of the target.
//
// Exception kinds used in this file: 3 NullReferenceException, 9 OverflowException.
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Returns the constant that replaces an instruction, or null when the instruction is neither of the two
    /// handled forms: sizeof of an integer or floating-point type, which gives an Int32 byte count, and ldsfld of
    /// IntPtr.Zero or UIntPtr.Zero, which gives a native integer 0.</summary>
    /// <returns>The stack type and the LLVM text of the constant.</returns>
    internal (CliType Type, string Value)? NativeIntegerConstant(Instruction instruction)
    {
        if (instruction.Op == OpCodes.Sizeof)
        {
            var type = TokenType(instruction);
            if (!type.IsInteger && !type.IsFloat)
                throw new CompilationException(
                    "Bounded sizeof supports scalar unmanaged types only; managed references and struct layout require an explicit interop contract"
                );
            // The size of the type in bytes. CliType.Bits reports 32 for the 8- and 16-bit kinds, so those are listed
            // explicitly.
            int size =
                type.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean ? 1
                : type.Kind is TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Char ? 2
                : type.Bits / 8;
            return (CliType.Int32, size.ToString());
        }
        // The other form: a load of the static field Zero of System.IntPtr or System.UIntPtr.
        if (instruction.Op != OpCodes.Ldsfld)
            return null;
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference || metadata.GetString(member.Name) != "Zero")
            return null;
        var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (
            metadata.GetString(parent.Namespace) != "System"
            || metadata.GetString(parent.Name) is not ("IntPtr" or "UIntPtr")
        )
            return null;
        // The native integer type that the parent type reference denotes. The field must be declared with that
        // type.
        var typeOfField = signatures.GetTypeFromReference(
            metadata,
            (TypeReferenceHandle)member.Parent,
            (byte)SignatureTypeKind.ValueType
        );
        if (member.DecodeFieldSignature(signatures, null) != typeOfField)
            throw new CompilationException("Invalid native integer zero contract");
        return (typeOfField, "0");
    }

    /// <summary>Recognises a call to a member of System.IntPtr or System.UIntPtr and returns the intrinsic for it.
    /// Returns null for other instructions and for members that are not supported.</summary>
    private RuntimeIntrinsic? NativeIntegerIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference)
            return null;
        var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        string typeName = metadata.GetString(parent.Name),
            name = metadata.GetString(member.Name);
        if (metadata.GetString(parent.Namespace) != "System" || typeName is not ("IntPtr" or "UIntPtr"))
            return null;
        // The native integer type that declares the member.
        var nativeType = CliType.Native(pointerBits, typeName == "UIntPtr");
        var signature = member.DecodeMethodSignature(signatures, null);
        var parameters = signature.ParameterTypes.ToArray();
        bool instance = signature.Header.IsInstance;
        // The arguments of the intrinsic. An instance member takes its receiver by address; the address is
        // read-only except for a constructor.
        var arguments = instance
            ? new[] { new CliType(TypeKind.ByRef, Element: nativeType, ReadOnly: name != ".ctor") }
                .Concat(parameters)
                .ToArray()
            : parameters;
        if (signature.GenericParameterCount != 0)
            throw new CompilationException("Invalid native integer member contract");
        // The static properties Size, MinValue and MaxValue are compile-time constants for the pointer size of the
        // target. The text of the constant is carried in the Runtime field of the intrinsic.
        if (!instance && parameters.Length == 0 && name is "get_Size" or "get_MaxValue" or "get_MinValue")
        {
            var result = name == "get_Size" ? CliType.Int32 : nativeType;
            if (signature.ReturnType != result)
                throw new CompilationException("Invalid native integer constant contract");
            var invariantCulture = System.Globalization.CultureInfo.InvariantCulture;
            bool nativeUnsigned = nativeType.Kind == TypeKind.NativeUInt,
                nativeWide = pointerBits == 64;
            string minimum =
                nativeUnsigned ? "0"
                : nativeWide ? long.MinValue.ToString(invariantCulture)
                : int.MinValue.ToString(invariantCulture);
            string maximum = nativeUnsigned
                ? (nativeWide ? ulong.MaxValue.ToString() : uint.MaxValue.ToString())
                : (nativeWide ? long.MaxValue.ToString() : int.MaxValue.ToString());
            string value = name switch
            {
                "get_Size" => (pointerBits / 8).ToString(invariantCulture),
                "get_MinValue" => minimum,
                _ => maximum,
            };
            return new(value, [], result, Special: "native_constant");
        }
        // A constructor that takes a 32- or 64-bit integer. With newobj the value is produced on the stack
        // ("native_construct"); with call the constructor stores into an existing location ("native_store").
        if (
            instance
            && name == ".ctor"
            && parameters.Length == 1
            && !parameters[0].IsNativeInteger
            && parameters[0].IsInteger
            && parameters[0].Bits >= 32
            && signature.ReturnType == CliType.Void
        )
        {
            bool create = instruction.Op == OpCodes.Newobj;
            return new(
                "",
                create ? parameters : arguments,
                create ? nativeType : CliType.Void,
                Receiver: !create,
                Constructor: create,
                Special: create ? "native_construct" : "native_store"
            );
        }
        // Conversions to the fixed-width integer types.
        if (instance && parameters.Length == 0 && name is "ToInt32" or "ToInt64" or "ToUInt32" or "ToUInt64")
        {
            var result = name switch
            {
                "ToInt32" => CliType.Int32,
                "ToInt64" => CliType.Int64,
                "ToUInt32" => CliType.UInt32,
                _ => CliType.UInt64,
            };
            if (signature.ReturnType != result)
                throw new CompilationException("Invalid native integer conversion contract");
            return new("", arguments, result, Receiver: true, Special: "native_convert");
        }
        // ToString(), GetHashCode() and Equals with an argument of the same native integer type.
        if (instance && parameters.Length == 0 && name == "ToString" && signature.ReturnType == CliType.String)
            return new("", arguments, CliType.String, Receiver: true, Special: "native_string");
        if (instance && parameters.Length == 0 && name == "GetHashCode" && signature.ReturnType == CliType.Int32)
            return new("", arguments, CliType.Int32, Receiver: true, Special: "native_hash");
        if (
            instance
            && parameters.SequenceEqual(new[] { nativeType })
            && name == "Equals"
            && signature.ReturnType == CliType.Boolean
        )
            return new("", arguments, CliType.Boolean, Receiver: true, Special: "native_equals");
        return null;
    }

    /// <summary>Writes the inline code of a "native_*" intrinsic.</summary>
    /// <param name="intrinsic">The intrinsic to lower.</param>
    /// <param name="values">The LLVM values of the arguments. For an instance member values[0] is the by-ref
    /// receiver.</param>
    /// <param name="line">Appends one LLVM instruction to the current block.</param>
    /// <param name="fresh">Returns an unused LLVM value name, including the leading "%".</param>
    /// <param name="addressOf">Emits the extraction of the address from a by-ref value and returns its name.</param>
    /// <param name="label">Starts a block with the given label.</param>
    /// <param name="failure">Returns the label of the block that raises the runtime exception of the given
    /// kind.</param>
    /// <returns>The LLVM value of the result, or null when the intrinsic is not a "native_*" one.</returns>
    private string? EmitNativeIntegerIntrinsic(
        RuntimeIntrinsic intrinsic,
        string[] values,
        Action<string> line,
        Func<string> fresh,
        Func<string, string> addressOf,
        Action<string> label,
        Func<int, string> failure
    )
    {
        if (!intrinsic.Special.StartsWith("native_"))
            return null;
        // A constant: the Runtime field holds its text.
        if (intrinsic.Special == "native_constant")
            return intrinsic.Runtime;
        // The type and LLVM value of the operand being worked on, initially the first argument.
        var source = intrinsic.Arguments[0];
        string value = values[0];
        // A by-ref first argument is the receiver of an instance member: a null address raises NullReferenceException
        // (kind 3), otherwise the native integer is loaded from it.
        if (source.IsByRef)
        {
            string address = addressOf(value),
                bad = fresh(),
                next = "native_receiver" + fresh()[1..];
            line($"{bad} = icmp eq ptr {address},null");
            line($"br i1 {bad},label %{failure(3)},label %{next}");
            label(next);
            source = source.Element!;
            value = fresh();
            line($"{value} = load {source.Llvm},ptr {address},align 4");
        }
        // Equals: an integer comparison widened to Int32.
        if (intrinsic.Special == "native_equals")
        {
            string comparison = fresh(),
                result = fresh();
            line($"{comparison} = icmp eq {source.Llvm} {value},{values[1]}");
            line($"{result} = zext i1 {comparison} to i32");
            return result;
        }
        // GetHashCode: a 32-bit value is its own hash code; a 64-bit value gives the XOR of its two halves.
        if (intrinsic.Special == "native_hash")
        {
            if (source.Bits == 32)
                return value;
            string high = fresh(),
                low = fresh(),
                upper = fresh(),
                result = fresh();
            line($"{high} = lshr i64 {value},32");
            line($"{low} = trunc i64 {value} to i32");
            line($"{upper} = trunc i64 {high} to i32");
            line($"{result} = xor i32 {low},{upper}");
            return result;
        }
        // ToString: the runtime's conversion to decimal text. An unsigned value goes through the unsigned 64-bit
        // function, zero-extended first when it has 32 bits.
        if (intrinsic.Special == "native_string")
        {
            bool unsigned = source.Kind == TypeKind.NativeUInt;
            if (unsigned && source.Bits == 32)
            {
                string wide = fresh();
                line($"{wide} = zext i32 {value} to i64");
                value = wide;
            }
            string result = fresh();
            line(
                $"{result} = call ptr @{(unsigned ? "ha_uint64_string" : source.Bits == 64 ? "ha_int64_string" : "ha_int32_string")}(ptr %ctx,{(unsigned ? "i64" : source.Llvm)} {value})"
            );
            return result;
        }
        // What remains converts between integer widths: construction, a store by a constructor, and ToInt32, ToInt64,
        // ToUInt32 and ToUInt64. target is the type produced. For a store the value converted is the constructor's
        // argument.
        var target = intrinsic.Special == "native_store" ? intrinsic.Arguments[0].Element! : intrinsic.Result;
        if (intrinsic.Special == "native_store")
        {
            source = intrinsic.Arguments[1];
            value = values[1];
        }
        // unsignedSource selects the limits of the range check and the kind of extension.
        bool unsignedSource = source.Kind is TypeKind.UInt32 or TypeKind.UInt64 or TypeKind.NativeUInt;
        // Narrowing from 64 to 32 bits is checked and raises OverflowException (kind 9). The limits follow the
        // signedness of the source: at most UInt32.MaxValue for an unsigned source, Int32.MinValue to Int32.MaxValue
        // for a signed one.
        if (source.Bits > target.Bits)
        {
            // The limits are right only when source and target have the same signedness. The members handled
            // here (the IntPtr and UIntPtr constructors, ToInt32 and ToUInt32) all do; refuse anything else
            // rather than check it against the wrong range.
            bool unsignedTarget = target.Kind is TypeKind.UInt32 or TypeKind.NativeUInt;
            if (unsignedSource != unsignedTarget)
                throw new CompilationException($"Unsupported native integer narrowing from {source} to {target}");
            string tooHigh = fresh(),
                bad = tooHigh;
            line(
                $"{tooHigh} = icmp {(unsignedSource ? "ugt" : "sgt")} i64 {value},{(unsignedSource ? uint.MaxValue.ToString() : int.MaxValue.ToString())}"
            );
            if (!unsignedSource)
            {
                string tooLow = fresh();
                bad = fresh();
                line($"{tooLow} = icmp slt i64 {value},-2147483648");
                line($"{bad} = or i1 {tooHigh},{tooLow}");
            }
            string next = "native_convert" + fresh()[1..];
            line($"br i1 {bad},label %{failure(9)},label %{next}");
            label(next);
        }
        // Truncate or extend to the width of the target. Equal widths need no instruction.
        if (source.Bits != target.Bits)
        {
            string converted = fresh();
            line(
                $"{converted} = {(source.Bits > target.Bits ? "trunc" : unsignedSource ? "zext" : "sext")} {source.Llvm} {value} to {target.Llvm}"
            );
            value = converted;
        }
        // A constructor called on an existing location writes the converted value through the address of the
        // receiver.
        if (intrinsic.Special == "native_store")
            line($"store {target.Llvm} {value},ptr {addressOf(values[0])},align 4");
        return value;
    }
}
