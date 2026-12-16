// Support for System.Nullable<T>.
//
// Nullable<T> is an ordinary struct of the library, defined in the compiled assembly with the fields `hasValue`
// and `value`, and is compiled like any other generic struct. Three things need compiler support and are here:
//   - recognizing the type (NullableElement), used wherever nullable values get special treatment;
//   - boxing and unboxing, which by the CLI rules never produce a boxed Nullable<T>: a nullable without a value
//     boxes to null and one with a value boxes to a box of T (EmitNullableHelpers);
//   - a scalar comparison intrinsic for the library's generic comparison helpers (NullableCompareIntrinsic).
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Recognizes a call of Compare on the library classes NullableComparison&lt;T&gt; or
    /// ComparisonServices&lt;T&gt; where T is an integer or floating-point type, and replaces it with an inline
    /// three-way comparison of the two values. For any other T this returns null and the call is resolved by
    /// the other mechanisms.
    /// </summary>
    /// <param name="instruction">A call-like instruction in <see cref="activeMethod"/>.</param>
    /// <returns>
    /// Null, or an intrinsic without a runtime function that takes two values of T, returns Int32 and has
    /// Special "nullable_compare".
    /// </returns>
    private RuntimeIntrinsic? NullableCompareIntrinsic(Instruction instruction)
    {
        // A method of a generic class instantiation is referenced by a MemberRef whose parent is a TypeSpec.
        var token = System.Reflection.Metadata.Ecma335.MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != System.Reflection.Metadata.HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((System.Reflection.Metadata.MemberReferenceHandle)token);
        if (
            member.Parent.Kind != System.Reflection.Metadata.HandleKind.TypeSpecification
            || metadata.GetString(member.Name) != "Compare"
        )
            return null;
        // The instantiated class, with the generic parameters of the calling method substituted.
        var owner = ResolveOwner(member.Parent, activeMethod?.Generic ?? GenericContext.Empty);
        if (
            owner.Definition.IsNil
            || TypeName(owner.Definition)
                is not (
                    "NilFramework.CompilerServices.NullableComparison`1"
                    or "NilFramework.CompilerServices.ComparisonServices`1"
                )
            || owner.GenericArguments is not { Length: 1 } args
        )
            return null;
        // Only scalar numbers (which include enums, Boolean and Char) are compared inline.
        var element = args[0];
        return element.IsInteger || element.IsFloat
            ? new("", [element, element], CliType.Int32, Special: "nullable_compare")
            : null;
    }

    /// <summary>
    /// If <paramref name="type"/> is an instantiation of System.Nullable&lt;T&gt;, returns T; otherwise null.
    /// </summary>
    internal CliType? NullableElement(CliType type) =>
        type.Kind == TypeKind.ValueType
        && !type.Definition.IsNil
        && metadata.GetString(metadata.GetTypeDefinition(type.Definition).Namespace) == "System"
        && metadata.GetString(metadata.GetTypeDefinition(type.Definition).Name) == "Nullable`1"
        && type.GenericArguments is { Length: 1 } args
            ? args[0]
            : null;

    /// <summary>
    /// The Nullable&lt;T&gt; instantiations that are boxed or unboxed somewhere in the program (filled by
    /// RememberBox) and therefore need the two helper functions.
    /// </summary>
    private readonly HashSet<CliType> nullableBoxes = [];

    /// <summary>
    /// Emits, for every type in <see cref="nullableBoxes"/>, the functions
    /// `ptr @ha_nullable_box_&lt;symbol&gt;(ctx, nullable)` and
    /// `nullable @ha_nullable_unbox_&lt;symbol&gt;(ctx, object)`.
    /// </summary>
    private void EmitNullableHelpers(StringBuilder output)
    {
        foreach (var type in nullableBoxes)
        {
            var element = NullableElement(type)!;
            var fields = Layout(type).Fields;
            int hasValueIndex = fields.Single(field => field.Name == "hasValue").Index,
                valueIndex = fields.Single(field => field.Name == "value").Index;
            // Box: when hasValue is 0 return null. Otherwise allocate a box of T; if the allocation fails,
            // ha_exception_raise_status turns the status stored in the context into the pending exception and
            // null is returned. Then copy the value into the payload field (element 1) of the box.
            output.AppendLine(
                $"define private ptr @ha_nullable_box_{type.Symbol}(ptr %ctx, {type.Llvm} %input) {{\nentry:\n  %has = extractvalue {type.Llvm} %input, {hasValueIndex}\n  %present = icmp ne i32 %has, 0\n  br i1 %present, label %box, label %empty\nempty:\n  ret ptr null\nbox:\n  %object = call ptr @ha_alloc(ptr %ctx, ptr @{BoxSymbol(element)}_info)\n  %ok = icmp ne ptr %object, null\n  br i1 %ok, label %store, label %failed\nfailed:\n  call void @ha_exception_raise_status(ptr %ctx, i32 0)\n  ret ptr null\nstore:\n  %payload = extractvalue {type.Llvm} %input, {valueIndex}\n  %address = getelementptr %{BoxSymbol(element)}, ptr %object, i32 0, i32 1\n  store {element.Llvm} %payload, ptr %address, align {pointerBits / 8}\n  ret ptr %object\n}}"
            );
            // Unbox: a null reference gives the all-zero nullable (hasValue 0). Otherwise unbox as T; the
            // unbox function returns null after raising an exception when the object is not a boxed T, and the
            // all-zero nullable is returned in that case as well. On success build the result with hasValue 1
            // and the loaded value.
            output.AppendLine(
                $"define private {type.Llvm} @ha_nullable_unbox_{type.Symbol}(ptr %ctx, ptr %object) {{\nentry:\n  %empty = icmp eq ptr %object, null\n  br i1 %empty, label %zero, label %unbox\nzero:\n  ret {type.Llvm} zeroinitializer\nunbox:\n  %address = call ptr @{UnboxFunction(element)}(ptr %ctx, ptr %object, ptr {TypeInfo(element)})\n  %ok = icmp ne ptr %address, null\n  br i1 %ok, label %load, label %zero\nload:\n  %payload = load {element.Llvm}, ptr %address, align {pointerBits / 8}\n  %first = insertvalue {type.Llvm} zeroinitializer, i32 1, {hasValueIndex}\n  %result = insertvalue {type.Llvm} %first, {element.Llvm} %payload, {valueIndex}\n  ret {type.Llvm} %result\n}}"
            );
        }
    }
}
