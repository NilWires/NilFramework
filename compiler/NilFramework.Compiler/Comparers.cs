// Compiler support for the framework's comparison helpers (framework/collections/Comparers.cs):
//   - ObjectComparison.TryEnum(object, object, out int) is a stub. Calls to it are replaced by calls to the
//     generated function ha_compare_boxed_enums, which orders two boxed values of the same enum type.
//   - ComparisonServices`1.Compare(T, T) is redirected to a more specific helper class when T is a Nullable,
//     a string or a type that implements IComparable of itself.
//
// ObjectEnumComparisonIntrinsic is called from Intrinsic (Sequences.cs), ResolveNullableOrder from ResolveMethod
// (Generics.cs) and EmitObjectEnumComparison from the module writer (AotCompiler.cs).
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Set when ObjectComparison.TryEnum is called, so that ha_compare_boxed_enums must be
    /// emitted.</summary>
    private bool objectEnumComparison;

    /// <summary>Recognises a call to ObjectComparison.TryEnum and returns the intrinsic that calls
    /// ha_compare_boxed_enums in its place. Returns null for any other instruction.</summary>
    private RuntimeIntrinsic? ObjectEnumComparisonIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // The name of the called method and the type definition that declares it, taken from either form of
        // token.
        string? name = null;
        TypeDefinitionHandle owner = default;
        if (token.Kind == HandleKind.MethodDefinition)
        {
            var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            name = metadata.GetString(method.Name);
            owner = method.GetDeclaringType();
        }
        if (token.Kind == HandleKind.MemberReference)
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)token);
            name = metadata.GetString(member.Name);
            if (member.Parent.Kind == HandleKind.TypeDefinition)
                owner = (TypeDefinitionHandle)member.Parent;
        }
        if (owner.IsNil || name != "TryEnum" || TypeName(owner) != "NilFramework.CompilerServices.ObjectComparison")
            return null;
        // The signature is checked on the method definition, so a call through a member reference is rejected.
        if (token.Kind != HandleKind.MethodDefinition)
            throw new CompilationException("Boxed enum comparison requires a local method definition");
        var definition = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        var signature = definition.DecodeSignature(signatures, null);
        if (
            (definition.Attributes & System.Reflection.MethodAttributes.Static) == 0
            || signature.GenericParameterCount != 0
            || signature.ReturnType != CliType.Boolean
            || !signature.ParameterTypes.SequenceEqual(
                new[] { CliType.Object, CliType.Object, new CliType(TypeKind.ByRef, Element: CliType.Int32) }
            )
        )
            throw new CompilationException("Invalid boxed enum comparison intrinsic signature");
        objectEnumComparison = true;
        // The Special tag starts with "numeric_", but EmitNumericIntrinsic (NumericIntrinsics.cs) leaves this tag
        // alone.
        return new(
            "ha_compare_boxed_enums",
            [CliType.Object, CliType.Object, new(TypeKind.ByRef, Element: CliType.Int32)],
            CliType.Boolean,
            Special: "numeric_enum_compare"
        );
    }

    /// <summary>Redirects ComparisonServices`1.Compare for element types that have a more specific comparison
    /// helper.</summary>
    /// <param name="instruction">The call instruction.</param>
    /// <param name="caller">The calling method, whose generic context closes the owner type of the call.</param>
    /// <returns>The Compare method of NullableOrder`1, StringOrder, ComparableValueOrder`1 or
    /// ComparableReferenceOrder`1. Null when the call is something else or the element type fits none of them; method
    /// resolution then continues in ResolveMethod.</returns>
    private MethodModel? ResolveNullableOrder(Instruction instruction, MethodModel caller)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (metadata.GetString(member.Name) != "Compare" || member.Parent.Kind != HandleKind.TypeSpecification)
            return null;
        // The ComparisonServices instantiation, closed in the caller's generic context. Its one type argument is
        // the element type.
        var owner = ResolveOwner(member.Parent, caller.Generic);
        if (
            owner.Definition.IsNil
            || TypeName(owner.Definition) != "NilFramework.CompilerServices.ComparisonServices`1"
            || owner.GenericArguments is not { Length: 1 } typeArguments
        )
            return null;
        // The type the helper is instantiated over, and the metadata name of the helper class.
        CliType element = typeArguments[0];
        string helperName;
        // A Nullable: NullableOrder instantiated over the underlying value type.
        if (NullableElement(element) is { } underlying)
        {
            element = underlying;
            helperName = "NullableOrder`1";
        }
        // A string: the non-generic StringOrder.
        else if (element == CliType.String)
            helperName = "StringOrder";
        else
        {
            // Any other type qualifies only when it implements IComparable of itself. For a value type the test is
            // made on its boxed form.
            var comparable = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
                TypeName(typeHandle) == "System.IComparable`1"
            );
            if (comparable.IsNil)
                return null;
            var contract = signatures.Construct(DefinedType(comparable), [element]);
            if (
                !Accepts(contract, element.Kind == TypeKind.ValueType ? new(TypeKind.Boxed, Element: element) : element)
            )
                return null;
            helperName = element.Kind == TypeKind.ValueType ? "ComparableValueOrder`1" : "ComparableReferenceOrder`1";
        }
        // Discover the Compare method of the helper. StringOrder takes no type argument.
        var helper = metadata.TypeDefinitions.First(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices." + helperName
        );
        var method = metadata
            .GetTypeDefinition(helper)
            .GetMethods()
            .Single(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Compare");
        return Discover(method, context: new GenericContext(helperName == "StringOrder" ? [] : [element], []));
    }

    /// <summary>Writes ha_compare_boxed_enums(ctx, left, right, result) when it is needed. When left is a boxed enum
    /// the function stores -1, 0 or 1 through the by-ref result and returns 1. When left is not a boxed enum it
    /// returns 0 and the result is 0. A right operand whose type differs from the type of left raises
    /// ArgumentException (kind 6).</summary>
    private void EmitObjectEnumComparison(StringBuilder output)
    {
        if (!objectEnumComparison)
            return;
        output.AppendLine(
            "define private i32 @ha_compare_boxed_enums(ptr %ctx, ptr %left, ptr %right, { ptr, ptr } %result) {\nentry:\n  %address = extractvalue { ptr, ptr } %result, 0\n  store i32 0, ptr %address, align 4"
        );
        int index = 0;
        // One group of blocks per boxed enum type: test left, require right to be a box of the same type, load both
        // values from the boxes and compare them as signed or unsigned numbers.
        foreach (var type in boxedValues.Where(boxedType => boxedType.IsEnum))
        {
            // "u" or "s", the prefix of the LLVM icmp predicate, chosen by UnsignedArrayNumber from the enum's
            // underlying kind.
            string predicatePrefix = UnsignedArrayNumber(type) ? "u" : "s";
            output.AppendLine(
                $"  %match{index} = call i32 @ha_object_type_equals(ptr %left, ptr {TypeInfo(new(TypeKind.Boxed, Element: type))})\n  %hit{index} = icmp ne i32 %match{index}, 0\n  br i1 %hit{index}, label %right{index}, label %next{index}\nright{index}:\n  %other{index} = call i32 @ha_object_type_equals(ptr %right, ptr {TypeInfo(new(TypeKind.Boxed, Element: type))})\n  %valid{index} = icmp ne i32 %other{index}, 0\n  br i1 %valid{index}, label %values{index}, label %invalid\nvalues{index}:\n  %lp{index} = getelementptr %{BoxSymbol(type)}, ptr %left, i32 0, i32 1\n  %rp{index} = getelementptr %{BoxSymbol(type)}, ptr %right, i32 0, i32 1\n  %a{index} = load {type.Llvm}, ptr %lp{index}, align 4\n  %b{index} = load {type.Llvm}, ptr %rp{index}, align 4\n  %lt{index} = icmp {predicatePrefix}lt {type.Llvm} %a{index}, %b{index}\n  %gt{index} = icmp {predicatePrefix}gt {type.Llvm} %a{index}, %b{index}\n  %positive{index} = select i1 %gt{index}, i32 1, i32 0\n  %order{index} = select i1 %lt{index}, i32 -1, i32 %positive{index}\n  store i32 %order{index}, ptr %address, align 4\n  ret i32 1\nnext{index}:"
            );
            index++;
        }
        output.AppendLine("  ret i32 0\ninvalid:\n  call void @ha_exception_raise(ptr %ctx, i32 6)\n  ret i32 1\n}");
    }
}
