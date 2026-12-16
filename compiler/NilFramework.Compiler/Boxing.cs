// Boxing of value types.
//
// A boxed value is a heap object consisting of the object header (a pointer to the type descriptor) followed by
// the value: the LLVM struct `%ha_box_<value> = { ptr, <value type> }`. Every value type that the program can
// box is recorded in boxedValues (RememberBox) and gets, in EmitBoxingGlobals, that struct type and a type
// descriptor for the box. The file also provides the list of all concrete types an object can have at run time
// (ReferenceCandidates), which the dispatch, type-test and equality generators iterate over, and the conversion
// of a box reference into the managed pointer that a struct method expects as `this` (EmitBoxedReceiver).
// Nullable<T> is boxed differently (as a box of T, or null); see NullableValues.cs.
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// The value types (primitives, enums and structs) for which a box type exists in the generated module.
    /// </summary>
    private readonly HashSet<CliType> boxedValues = [];

    /// <summary>
    /// Whether a value of <paramref name="type"/> can be boxed: an integer (this includes Boolean, Char, native
    /// integers and enums), a floating-point number or a struct.
    /// </summary>
    internal static bool Boxable(CliType type) => type.IsInteger || type.IsFloat || type.Kind == TypeKind.ValueType;

    /// <summary>
    /// The base name of the generated symbols for a value type: "ha_enum_&lt;row&gt;" for an enum (row number of
    /// its definition), the layout symbol for a struct, "ha_value_&lt;Kind&gt;" for a primitive. With the suffix
    /// "_info" it names the type descriptor of the unboxed value.
    /// </summary>
    private static string ValueSymbol(CliType type) =>
        type.IsEnum ? "ha_enum_" + System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(type.EnumDefinition)
        : type.Kind == TypeKind.ValueType ? type.Symbol
        : "ha_value_" + type.Kind;

    /// <summary>
    /// The name of the box of a value type. "%&lt;name&gt;" is the LLVM struct type of the box object and
    /// "@&lt;name&gt;_info" its type descriptor.
    /// </summary>
    private static string BoxSymbol(CliType type) => "ha_box_" + ValueSymbol(type);

    /// <summary>
    /// The function that unboxes to <paramref name="type"/>: checks the object's type and returns the address
    /// of the value inside the box. Normally the runtime's ha_unbox. For an integer type that is also the
    /// underlying type of some boxed enum, the generated ha_unbox_enum_&lt;Kind&gt; is used instead, which also
    /// accepts boxes of every recorded type of that integer kind (the CLI allows unboxing an enum as its
    /// underlying type and the reverse).
    /// </summary>
    private string UnboxFunction(CliType type) =>
        type.IsInteger && boxedValues.Any(valueType => valueType.IsEnum && valueType.Kind == type.Kind)
            ? "ha_unbox_enum_" + type.Kind
            : "ha_unbox";

    /// <summary>
    /// Records that values of <paramref name="type"/> are boxed somewhere in the program, so that the box type
    /// and its descriptor are emitted and the box counts as a concrete runtime type.
    /// </summary>
    /// <exception cref="CompilationException">The type cannot be boxed.</exception>
    private void RememberBox(CliType type)
    {
        // Boxing a Nullable<T> produces a box of T or null. Record the nullable for its conversion helpers
        // (EmitNullableHelpers) and record the box of the underlying type instead.
        if (NullableElement(type) is { } element)
        {
            Layout(type);
            nullableBoxes.Add(type);
            RememberBox(element);
            return;
        }
        if (type.IsReference)
            return; // box !!T is an identity operation for a concrete reference T.
        if (!Boxable(type))
            throw new CompilationException("Unsupported boxing type");
        // A ref struct must not leave the stack.
        if (IsByRefLike(type))
            throw new CompilationException("Ref-like values cannot be boxed");
        // The box embeds the struct, so its layout must exist.
        if (type.Kind == TypeKind.ValueType)
            Layout(type);
        boxedValues.Add(type);
    }

    /// <summary>
    /// Whether <paramref name="type"/> is a ref struct, that is, its definition carries
    /// System.Runtime.CompilerServices.IsByRefLikeAttribute.
    /// </summary>
    private bool IsByRefLike(CliType type)
    {
        if (type.Definition.IsNil)
            return false;
        // The attribute type is identified through the constructor the attribute row refers to. Only a
        // constructor given as a member reference on a type reference is recognized.
        foreach (var handle in metadata.GetTypeDefinition(type.Definition).GetCustomAttributes())
        {
            var attribute = metadata.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != System.Reflection.Metadata.HandleKind.MemberReference)
                continue;
            var constructor = metadata.GetMemberReference(
                (System.Reflection.Metadata.MemberReferenceHandle)attribute.Constructor
            );
            if (constructor.Parent.Kind != System.Reflection.Metadata.HandleKind.TypeReference)
                continue;
            // The attribute class is the type that declares the constructor.
            var owner = metadata.GetTypeReference((System.Reflection.Metadata.TypeReferenceHandle)constructor.Parent);
            if (
                metadata.GetString(owner.Namespace) == "System.Runtime.CompilerServices"
                && metadata.GetString(owner.Name) == "IsByRefLikeAttribute"
            )
                return true;
        }
        return false;
    }

    /// <summary>
    /// The concrete types an object can have at run time, as known so far: every non-abstract class with a
    /// layout, the box of every boxed value type, and every array type. Delegates, strings, plain Object and
    /// the built-in exceptions are not included; callers that need them add them.
    /// </summary>
    private IEnumerable<CliType> ReferenceCandidates() =>
        layouts
            .Values.Where(layout =>
                !layout.Interface
                && !layout.ValueType
                && (metadata.GetTypeDefinition(layout.Handle).Attributes & System.Reflection.TypeAttributes.Abstract)
                    == 0
            )
            .Select(layout => layout.Type)
            .Concat(boxedValues.Select(valueType => new CliType(TypeKind.Boxed, Element: valueType)))
            .Concat(arrays.Keys);

    /// <summary>
    /// Emits the conversion of a reference to a boxed value into the managed pointer that an instance method of
    /// the value type takes as `this`: the pair { address of the value inside the box, the box object }. The
    /// second element is the owner that keeps the box alive while the pointer is in use.
    /// </summary>
    /// <param name="type">The boxed type (Kind Boxed; Element is the value type).</param>
    /// <param name="receiver">LLVM operand holding the box reference.</param>
    /// <param name="id">Suffix that makes the emitted temporaries unique within the function.</param>
    /// <returns>The name of the LLVM value holding the pair.</returns>
    private string EmitBoxedReceiver(StringBuilder output, CliType type, string receiver, string id)
    {
        output.AppendLine(
            $"  %boxdata_{id} = getelementptr %{BoxSymbol(type.Element!)}, ptr {receiver}, i32 0, i32 1\n  %boxpair_{id} = insertvalue {{ ptr, ptr }} zeroinitializer, ptr %boxdata_{id}, 0\n  %boxthis_{id} = insertvalue {{ ptr, ptr }} %boxpair_{id}, ptr {receiver}, 1"
        );
        return "%boxthis_" + id;
    }

    /// <summary>
    /// Emits the globals that boxing needs: per boxed value type the box struct type and the type descriptors,
    /// then the enum-aware unbox functions, then the Nullable helpers.
    /// </summary>
    private void EmitBoxingGlobals(StringBuilder output)
    {
        output.AppendLine("declare ptr @ha_unbox(ptr, ptr, ptr)");
        // The descriptors below are %ha_type_info constants (HaType in nilframework_runtime.h) with the fields
        // { abi_version, object_bytes, reference_count, reference_offsets, kind, element_bytes, base_type }.
        // The first field is the runtime ABI version, 5.
        foreach (var type in boxedValues)
        {
            // Descriptor of the bare primitive or enum value: its storage size in bytes (4 or 8), no
            // references, kind 4 (HA_TYPE_VALUE). A struct already has its descriptor from its layout.
            if (type.Kind != TypeKind.ValueType)
                output.AppendLine(
                    $"@{ValueSymbol(type)}_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 {type.Bits / 8}, i32 0, ptr null, i32 4, i32 0, ptr null }}"
                );
            // The box object: header pointer, then the value.
            string symbol = BoxSymbol(type);
            output.AppendLine($"%{symbol} = type {{ ptr, {type.Llvm} }}");
            // References inside a boxed struct, as element paths from the start of the box: the struct's own
            // paths prefixed with 1, the index of the value within the box.
            var paths =
                type.Kind == TypeKind.ValueType
                    ? ReferencePaths(Layout(type)).Select(path => new[] { 1 }.Concat(path).ToArray()).ToArray()
                    : [];
            // The offset table for the garbage collector. "getelementptr from null, converted to integer" is
            // the LLVM constant expression for the byte offset of an element.
            if (paths.Length != 0)
                output.AppendLine(
                    $"@{symbol}_refs = private constant [{paths.Length} x i32] [{string.Join(", ", paths.Select(path => $"i32 ptrtoint (ptr getelementptr (%{symbol}, ptr null, i32 0, {string.Join(", ", path.Select(i => "i32 " + i))}) to i32)"))}]"
                );
            // Descriptor of the box: size of the whole box, the reference table, kind 6 (HA_TYPE_BOX), the
            // byte offset of the value within the box in element_bytes, and the value's own descriptor as
            // base_type.
            output.AppendLine(
                $"@{symbol}_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 ptrtoint (ptr getelementptr (%{symbol}, ptr null, i32 1) to i32), i32 {paths.Length}, ptr {(paths.Length == 0 ? "null" : "@" + symbol + "_refs")}, i32 6, i32 ptrtoint (ptr getelementptr (%{symbol}, ptr null, i32 0, i32 1) to i32), ptr {TypeInfo(type)} }}"
            );
        }
        // One ha_unbox_enum_<Kind> per integer kind that underlies a boxed enum (see UnboxFunction). It tries
        // every recorded boxed type of that kind, the enums and the plain integer alike: when the object is
        // exactly that box, it unboxes it as that type. Otherwise it falls back to ha_unbox with the type the
        // caller expected, which raises NullReferenceException for null and InvalidCastException for any
        // other object.
        foreach (
            var kind in boxedValues.Where(valueType => valueType.IsEnum).Select(valueType => valueType.Kind).Distinct()
        )
        {
            output.AppendLine(
                $"define private ptr @ha_unbox_enum_{kind}(ptr %ctx, ptr %object, ptr %expected) {{\nentry:"
            );
            // index numbers the tests to keep labels and temporaries unique.
            int index = 0;
            foreach (var candidate in boxedValues.Where(valueType => valueType.Kind == kind))
            {
                // Test for this candidate's box, then unbox with the candidate's own value descriptor.
                output.AppendLine(
                    $"  %match{index} = call i32 @ha_object_type_equals(ptr %object, ptr @{BoxSymbol(candidate)}_info)\n  %ok{index} = icmp ne i32 %match{index}, 0\n  br i1 %ok{index}, label %found{index}, label %next{index}\nfound{index}:"
                );
                output.AppendLine(
                    $"  %value{index} = call ptr @ha_unbox(ptr %ctx, ptr %object, ptr {TypeInfo(candidate)})\n  ret ptr %value{index}\nnext{index}:"
                );
                index++;
            }
            output.AppendLine(
                "  %fallback = call ptr @ha_unbox(ptr %ctx, ptr %object, ptr %expected)\n  ret ptr %fallback\n}"
            );
        }
        EmitNullableHelpers(output);
    }
}
