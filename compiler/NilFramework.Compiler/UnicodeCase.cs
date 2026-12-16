// Upper- and lower-casing of single characters without a globalization library.
//
// Char.ToUpper, ToLower, ToUpperInvariant and ToLowerInvariant, and the stubs StringAlgorithms.UpperScalar and
// LowerScalar used by the framework's string casing code, become calls to two generated functions, ha_unicode_upper
// and ha_unicode_lower. Each is a binary search over a constant table of code point ranges, computed while compiling
// from .NET's invariant case mappings. Only the directions the program uses are emitted.
//
// UnicodeCaseIntrinsic is called from Intrinsic (Sequences.cs) and EmitUnicodeCase from the module writer
// (AotCompiler.cs).
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>The casing directions in use: true for upper case, false for lower case.</summary>
    private readonly HashSet<bool> unicodeCaseOperations = [];

    /// <summary>Every Unicode scalar whose invariant lower- or upper-case form differs from the scalar, together with
    /// both forms, in ascending order. Built on first use.</summary>
    private static readonly Lazy<(int Input, int Lower, int Upper)[]> unicodeCaseMappings = new(() =>
    {
        var result = new List<(int, int, int)>();
        for (int scalar = 0; scalar <= 0x10ffff; scalar++)
        {
            // Surrogate code points are not scalars.
            if (!Rune.IsValid(scalar))
                continue;
            var rune = new Rune(scalar);
            int lower = Rune.ToLowerInvariant(rune).Value,
                upper = Rune.ToUpperInvariant(rune).Value;
            if (lower != scalar || upper != scalar)
                result.Add((scalar, lower, upper));
        }
        return result.ToArray();
    });

    /// <summary>Recognises the casing calls named in the file header and returns an intrinsic that calls
    /// ha_unicode_upper or ha_unicode_lower. Returns null for any other instruction.</summary>
    private RuntimeIntrinsic? UnicodeCaseIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // System.Char methods. The culture-sensitive ToUpper(char) and ToLower(char) get the same invariant mapping
        // as the Invariant variants.
        if (token.Kind == HandleKind.MemberReference)
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)token);
            if (member.Parent.Kind != HandleKind.TypeReference)
                return null;
            var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            string operation = metadata.GetString(member.Name);
            if (
                metadata.GetString(parent.Namespace) != "System"
                || metadata.GetString(parent.Name) != "Char"
                || operation is not ("ToLower" or "ToLowerInvariant" or "ToUpper" or "ToUpperInvariant")
            )
                return null;
            // Only the overloads char F(char) are handled.
            var requested = member.DecodeMethodSignature(signatures, null);
            if (
                requested.Header.IsInstance
                || requested.GenericParameterCount != 0
                || requested.ReturnType != CliType.Char
                || !requested.ParameterTypes.SequenceEqual(new[] { CliType.Char })
            )
                return null;
            bool charUpper = operation is "ToUpper" or "ToUpperInvariant";
            unicodeCaseOperations.Add(charUpper);
            return new(
                charUpper ? "ha_unicode_upper" : "ha_unicode_lower",
                [CliType.Char],
                CliType.Char,
                Special: "string_algorithm"
            );
        }
        // The framework's own stubs, which take and return a scalar value as Int32.
        if (token.Kind != HandleKind.MethodDefinition)
            return null;
        var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        string name = metadata.GetString(method.Name);
        if (
            TypeName(method.GetDeclaringType()) != "NilFramework.CompilerServices.StringAlgorithms"
            || name is not ("LowerScalar" or "UpperScalar")
        )
            return null;
        var signature = method.DecodeSignature(signatures, null);
        if (
            signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != CliType.Int32
            || !signature.ParameterTypes.SequenceEqual(new[] { CliType.Int32 })
        )
            throw new CompilationException("Invalid Unicode casing helper contract");
        bool upper = name == "UpperScalar";
        unicodeCaseOperations.Add(upper);
        return new(
            upper ? "ha_unicode_upper" : "ha_unicode_lower",
            [CliType.Int32],
            CliType.Int32,
            Special: "string_algorithm"
        );
    }

    /// <summary>Writes, for each direction in use, the range table @ha_unicode_&lt;direction&gt;_ranges and the
    /// lookup function ha_unicode_&lt;direction&gt;(ctx, scalar).</summary>
    private void EmitUnicodeCase(StringBuilder output)
    {
        foreach (bool upper in unicodeCaseOperations)
        {
            string operation = upper ? "upper" : "lower";
            // The scalars that change in this direction.
            var mappings = unicodeCaseMappings
                .Value.Where(mapping => (upper ? mapping.Upper : mapping.Lower) != mapping.Input)
                .ToArray();
            // Compress the mappings into ranges. A range covers the scalars from Start to End that all move by the
            // same Delta. Mask is 0 when every scalar of the range is mapped and 1 when only every second one is; a
            // scalar is mapped when ((scalar - Start) & Mask) == 0.
            var ranges = new List<(int Start, int End, int Mask, int Delta)>();
            for (int i = 0; i < mappings.Length; )
            {
                // The first scalar of the range and its distance to the mapped form, the last scalar of the range so
                // far, and the distance between mapped scalars (1 or 2).
                int start = mappings[i].Input,
                    delta = (upper ? mappings[i].Upper : mappings[i].Lower) - start,
                    end = start,
                    step = 1;
                // The step is decided by the next mapping: it is taken when that mapping is 1 or 2 scalars away and
                // has the same delta.
                if (i + 1 < mappings.Length)
                {
                    var next = mappings[i + 1];
                    int distance = next.Input - start;
                    if (distance is 1 or 2 && (upper ? next.Upper : next.Lower) - next.Input == delta)
                        step = distance;
                }
                i++;
                // Extend the range while the following mappings keep the same step and delta.
                while (
                    i < mappings.Length
                    && mappings[i].Input - end == step
                    && (upper ? mappings[i].Upper : mappings[i].Lower) - mappings[i].Input == delta
                )
                    end = mappings[i++].Input;
                ranges.Add((start, end, step - 1, delta));
            }
            string rowType = "{ i32, i32, i32, i32 }",
                tableType = $"[{ranges.Count} x {rowType}]",
                tableSymbol = "ha_unicode_" + operation + "_ranges";
            output.AppendLine(
                $"@{tableSymbol} = private constant {tableType} [{string.Join(", ", ranges.Select(range => $"{rowType} {{ i32 {range.Start}, i32 {range.End}, i32 {range.Mask}, i32 {range.Delta} }}"))}]"
            );
            // The function is a binary search for the range that contains %scalar: %low and %high bound the search
            // and %mid is the probed row. Inside a range the mask decides whether the scalar is mapped. A mapped
            // scalar has the delta added; every other scalar is returned unchanged.
            output.AppendLine(
                $"define private i32 @ha_unicode_{operation}(ptr %ctx,i32 %scalar) {{\nentry:\n  br label %search\nsearch:\n  %low = phi i32 [0,%entry],[%low,%left],[%next,%right]\n  %high = phi i32 [{ranges.Count},%entry],[%mid,%left],[%high,%right]\n  %more = icmp ult i32 %low,%high\n  br i1 %more,label %probe,label %identity\nprobe:\n  %sum = add i32 %low,%high\n  %mid = lshr i32 %sum,1\n  %base = getelementptr {tableType},ptr @{tableSymbol},i32 0,i32 %mid\n  %startptr = getelementptr {rowType},ptr %base,i32 0,i32 0\n  %start = load i32,ptr %startptr\n  %below = icmp ult i32 %scalar,%start\n  br i1 %below,label %left,label %checkend\ncheckend:\n  %endptr = getelementptr {rowType},ptr %base,i32 0,i32 1\n  %end = load i32,ptr %endptr\n  %above = icmp ugt i32 %scalar,%end\n  br i1 %above,label %right,label %mapped\nleft:\n  br label %search\nright:\n  %next = add i32 %mid,1\n  br label %search\nmapped:\n  %maskptr = getelementptr {rowType},ptr %base,i32 0,i32 2\n  %mask = load i32,ptr %maskptr\n  %offset = sub i32 %scalar,%start\n  %parity = and i32 %offset,%mask\n  %included = icmp eq i32 %parity,0\n  %deltaptr = getelementptr {rowType},ptr %base,i32 0,i32 3\n  %delta = load i32,ptr %deltaptr\n  %value = add i32 %scalar,%delta\n  %result = select i1 %included,i32 %value,i32 %scalar\n  ret i32 %result\nidentity:\n  ret i32 %scalar\n}}"
            );
        }
    }
}
