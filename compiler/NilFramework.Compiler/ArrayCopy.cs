// Array.Copy and Array.CopyTo.
//
// Both are called on System.Array references, so the element types are known only at run time, and Array.Copy
// converts elements (widening numbers, boxing, unboxing, casting references). The runtime's own ha_array_copy
// copies byte arrays only. When the assembly contains the framework helper ArrayCopy<TSource, TTarget>
// (framework/collections/ArrayCopy.cs), the compiler instead
//   1. records the static array types at every copy call site (the verifier calls RememberArrayCopySite);
//   2. instantiates the helper's Copy method for every pair of array types of the program that such a site
//      could receive and whose elements Array.Copy may convert (DiscoverArrayCopies);
//   3. emits the function ha_managed_array_copy, which validates the arguments, compares the run-time types
//      of the two arrays with each pair in turn and calls the matching instantiation (EmitArrayCopies).
// Inside the helper, the methods Convert and RejectNull are placeholders that ArrayConversionIntrinsic replaces
// for the element types of each instantiation.
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>True when a copy call uses the generated <c>ha_managed_array_copy</c>.</summary>
    private bool managedArrayCopy;

    /// <summary>
    /// Returns the name of the function an Array.Copy or CopyTo call site calls: the generated dispatcher when
    /// the framework helper is present in the assembly, otherwise the runtime's <c>ha_array_copy</c>, for which
    /// the verifier accepts only statically typed byte arrays.
    /// </summary>
    private string ArrayCopyRuntime()
    {
        if (
            metadata.TypeDefinitions.Any(typeHandle =>
                TypeName(typeHandle) == "NilFramework.CompilerServices.ArrayCopy`2"
            )
        )
        {
            managedArrayCopy = true;
            return "ha_managed_array_copy";
        }
        return "ha_array_copy";
    }

    /// <summary>
    /// The pairs of array types the dispatcher handles, each with the helper instantiation that copies it.
    /// A null method means the pair is copied by the runtime's <c>ha_array_copy</c>.
    /// </summary>
    private readonly Dictionary<(CliType Source, CliType Target), MethodModel?> arrayCopies = [];

    /// <summary>The static types of the source and target operands at every copy call site.</summary>
    private readonly HashSet<(CliType Source, CliType Target)> arrayCopySites = [];

    /// <summary>
    /// Called by the IL verifier for each call of the generated dispatcher, with the types the two array
    /// operands have on the evaluation stack.
    /// </summary>
    internal void RememberArrayCopySite(CliType source, CliType target) => arrayCopySites.Add((source, target));

    /// <summary>
    /// True for the unsigned integer element types, Char included. Decides between zero and sign extension.
    /// </summary>
    private static bool UnsignedArrayNumber(CliType type) =>
        type.Kind is TypeKind.Byte or TypeKind.UInt16 or TypeKind.Char or TypeKind.UInt32 or TypeKind.UInt64;

    /// <summary>
    /// True for the element types that take part in numeric conversion: floating-point types and integers of
    /// fixed size, Char included; not Boolean and not the native integers. An enum counts as its integer type.
    /// </summary>
    private static bool ArrayNumber(CliType type) =>
        type.IsFloat || type.IsInteger && !type.IsNativeInteger && type.Kind != TypeKind.Boolean;

    /// <summary>True when the type is an interface (IDisposable is a built-in type of the compiler).</summary>
    private bool CopyInterfaceType(CliType type) =>
        type == CliType.Disposable || !type.Definition.IsNil && IsInterface(type.Definition);

    /// <summary>
    /// Whether a copy from an array with element type <paramref name="source"/> into one with element type
    /// <paramref name="target"/> can succeed for at least some element values. A false result means the pair
    /// gets no copy routine, and the dispatcher reports an array type mismatch for it at run time.
    /// </summary>
    private bool CanCopyArrayElement(CliType source, CliType target)
    {
        if (source == target)
            return true;
        // nint and nuint arrays are interchangeable when the widths agree.
        if (source.IsNativeInteger && target.IsNativeInteger)
            return source.Bits == target.Bits;
        // Numbers: the cases below, in order.
        if (ArrayNumber(source) && ArrayNumber(target))
        {
            // A floating-point source widens only from float to double.
            if (source.IsFloat)
                return source.Kind == TypeKind.Single && target.Kind == TypeKind.Double;
            // Any integer may be copied into a float or double array.
            if (target.IsFloat)
                return true;
            // Integer to integer, decided by the element sizes in bytes.
            int sourceBytes = ElementBytes(source),
                targetBytes = ElementBytes(target);
            // Same size: accepted (signed and unsigned of one width, an enum and its underlying type), except
            // between Char and Int16.
            if (sourceBytes == targetBytes)
                return !(
                    source.Kind == TypeKind.Char && target.Kind == TypeKind.Int16
                    || target.Kind == TypeKind.Char && source.Kind == TypeKind.Int16
                );
            // Larger target: an unsigned source fits any wider type; a signed source needs a signed target.
            return targetBytes > sourceBytes && (UnsignedArrayNumber(source) || !UnsignedArrayNumber(target));
        }
        // References: an upcast always works, a downcast may work depending on the objects, and a cast to or
        // from an interface may work for any class. The helper casts each element and throws when it fails.
        if (source.IsReference && target.IsReference)
            return Accepts(source, target)
                || Accepts(target, source)
                || CopyInterfaceType(source)
                || CopyInterfaceType(target);
        // Value to reference: boxing. The target must be able to hold the boxed value (a Nullable boxes as
        // its underlying type).
        if (!source.IsReference && target.IsReference)
            return Accepts(target, new(TypeKind.Boxed, Element: NullableElement(source) ?? source));
        // Reference to value: unboxing. Possible when the source elements can be boxes of the target type.
        if (source.IsReference && !target.IsReference)
            return source == CliType.Object
                || Accepts(source, new(TypeKind.Boxed, Element: NullableElement(target) ?? target));
        return false;
    }

    /// <summary>
    /// Fills <see cref="arrayCopies"/>. Called from the discovery loop of the compilation after each round of
    /// verification, because verifying new methods adds copy sites and array types, and the helper
    /// instantiations discovered here are themselves new methods to verify.
    /// </summary>
    private void DiscoverArrayCopies()
    {
        if (!managedArrayCopy)
            return;
        var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.ArrayCopy`2"
        );
        if (owner.IsNil)
            throw new CompilationException("General Array.Copy requires the NilFramework collections profile");
        var handle = metadata
            .GetTypeDefinition(owner)
            .GetMethods()
            .Single(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Copy");
        // Repeat until a pass adds no pair: discovering an instantiation can register further array types.
        bool changed;
        do
        {
            int count = arrayCopies.Count;
            foreach (var source in arrays.Keys.ToArray())
            foreach (var target in arrays.Keys.ToArray())
            {
                var key = (source, target);
                // Skip a pair that is already handled, that no call site could pass (the static types at
                // some site must accept both arrays), or whose elements cannot be converted.
                if (
                    arrayCopies.ContainsKey(key)
                    || !arrayCopySites.Any(site => Accepts(site.Source, source) && Accepts(site.Target, target))
                    || !CanCopyArrayElement(source.Element!, target.Element!)
                )
                    continue;
                // Preserve the existing ABI-5 memmove path for compatible
                // byte representations instead of emitting managed byte loops.
                if (
                    source.Element!.IsInteger
                    && target.Element!.IsInteger
                    && ElementBytes(source.Element) == 1
                    && ElementBytes(target.Element) == 1
                )
                {
                    arrayCopies.Add(key, null);
                    continue;
                }
                // Instantiate ArrayCopy<source element, target element>.Copy (the first list of a GenericContext
                // holds the type arguments of the class) and check the signature the dispatcher calls it with.
                var implementation = Discover(
                    handle,
                    context: new GenericContext([source.Element!, target.Element!], [])
                );
                if (
                    !implementation.IsStatic
                    || implementation.Native
                    || implementation.Signature.ReturnType != CliType.Void
                    || !implementation.Arguments.SequenceEqual(
                        new[] { source, CliType.Int32, target, CliType.Int32, CliType.Int32 }
                    )
                )
                    throw new CompilationException(
                        "Array.Copy profile helper requires static void Copy(TSource[],int,TTarget[],int,int)"
                    );
                arrayCopies.Add(key, implementation);
            }
            // Extend the virtual dispatch tables (TypeSystem.cs) for the methods and types discovered above.
            DiscoverDispatch();
            changed = count != arrayCopies.Count;
        } while (changed);
    }

    /// <summary>
    /// Recognizes, inside an instantiation of the framework helper <c>ArrayCopy&lt;TSource, TTarget&gt;</c>, the
    /// calls of its placeholder methods <c>RejectNull()</c> and <c>Convert(TSource)</c>, and replaces them
    /// according to the two element types. Returns null for any other call, and for a Convert between types
    /// that the helper's own C# body (box, then cast to TTarget) converts correctly.
    /// </summary>
    private RuntimeIntrinsic? ArrayConversionIntrinsic(Instruction instruction)
    {
        var token = System.Reflection.Metadata.Ecma335.MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        // A method of a generic class called from that class is named by a member reference whose parent is
        // a type specification (the class with its own type parameters as arguments).
        if (
            member.Parent.Kind != HandleKind.TypeSpecification
            || metadata.GetString(member.Name) is not ("Convert" or "RejectNull")
        )
            return null;
        // Resolve the parent in the context of the method being compiled; args are then the concrete
        // TSource (args[0]) and TTarget (args[1]) of this instantiation.
        var owner = ResolveOwner(member.Parent, activeMethod?.Generic ?? GenericContext.Empty);
        if (
            owner.Definition.IsNil
            || TypeName(owner.Definition) != "NilFramework.CompilerServices.ArrayCopy`2"
            || owner.GenericArguments is not { Length: 2 } args
        )
            return null;
        var signature = member.DecodeMethodSignature(signatures, new GenericContext(args, []));
        bool reject = metadata.GetString(member.Name) == "RejectNull";
        if (
            signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != (reject ? CliType.Boolean : args[1])
            || !signature.ParameterTypes.SequenceEqual(reject ? Array.Empty<CliType>() : new[] { args[0] })
        )
            throw new CompilationException("Invalid Array.Copy conversion helper contract");
        // RejectNull() becomes a constant ("enum_constant" yields the value passed in ExceptionKind): 1 when
        // the target element is a value type other than Nullable, which cannot represent a null source
        // element, so the helper throws InvalidCastException for one; 0 otherwise.
        if (metadata.GetString(member.Name) == "RejectNull")
            return new(
                "",
                [],
                CliType.Boolean,
                Special: "enum_constant",
                ExceptionKind: !args[1].IsReference && NullableElement(args[1]) == null ? 1 : 0
            );
        // Convert between identical types, native integers or two numbers is emitted inline ("array_convert":
        // the value unchanged, or a sign/zero extension or an integer-to-float or float-to-double conversion).
        // For two different numeric types the helper's C# body would not do: a boxed value unboxes only to its
        // own type. A numeric pair that CanCopyArrayElement does not allow is a compile error.
        if (ArrayNumber(args[0]) && ArrayNumber(args[1]) && !CanCopyArrayElement(args[0], args[1]))
            throw new CompilationException("Unsupported primitive array conversion");
        if (
            args[0] == args[1]
            || args[0].IsNativeInteger && args[1].IsNativeInteger
            || ArrayNumber(args[0]) && ArrayNumber(args[1])
        )
            return new("", [args[0]], args[1], Special: "array_convert", NullableResult: args[1].IsReference);
        // Every other pair (boxing, unboxing, reference casts) is left to the C# body of Convert.
        return null;
    }

    /// <summary>
    /// Emits <c>ha_managed_array_copy(ctx, source, si, target, ti, count)</c>, the function every Array.Copy
    /// and CopyTo call site calls when the framework helper is present. si and ti are the start indices.
    /// </summary>
    private void EmitArrayCopies(StringBuilder output)
    {
        if (!managedArrayCopy)
            return;
        // The fixed first part validates the arguments. The numbers passed to
        // ha_exception_raise are HA_EX_* kinds of the runtime header:
        //   entry/null:       either array null             -> 7, ArgumentNullException
        //   length/badlength: count or an index negative    -> 8, ArgumentOutOfRangeException
        //   bounds/badrange:  index beyond the length, or count larger than what remains after the index, in
        //                     either array                  -> 6, ArgumentException
        // The comparisons in "bounds" are unsigned, which is valid because negative values were rejected
        // before. Control then falls into the "dispatch" block, which the loop below fills.
        output.AppendLine(
            """
define private void @ha_managed_array_copy(ptr %ctx, ptr %source, i32 %si, ptr %target, i32 %ti, i32 %count) {
entry:
  %snil = icmp eq ptr %source, null
  %tnil = icmp eq ptr %target, null
  %nil = or i1 %snil, %tnil
  br i1 %nil, label %null, label %length
null:
  call void @ha_exception_raise(ptr %ctx, i32 7)
  ret void
length:
  %negative = icmp slt i32 %count, 0
  %snegative = icmp slt i32 %si, 0
  %tnegative = icmp slt i32 %ti, 0
  %indices = or i1 %snegative, %tnegative
  %bad = or i1 %negative, %indices
  br i1 %bad, label %badlength, label %bounds
badlength:
  call void @ha_exception_raise(ptr %ctx, i32 8)
  ret void
bounds:
  %slength = call i32 @ha_sequence_length(ptr %ctx, ptr %source)
  %tlength = call i32 @ha_sequence_length(ptr %ctx, ptr %target)
  %supper = icmp ugt i32 %si, %slength
  %tupper = icmp ugt i32 %ti, %tlength
  %sremaining = sub i32 %slength, %si
  %tremaining = sub i32 %tlength, %ti
  %scount = icmp ugt i32 %count, %sremaining
  %tcount = icmp ugt i32 %count, %tremaining
  %range = or i1 %supper, %tupper
  %counts = or i1 %scount, %tcount
  %invalid = or i1 %range, %counts
  br i1 %invalid, label %badrange, label %dispatch
badrange:
  call void @ha_exception_raise(ptr %ctx, i32 6)
  ret void
dispatch:
"""
        );
        // One test per known pair, chained: when the run-time type of the source and of the target are exactly
        // the pair's array types (ha_object_type_equals compares the object's descriptor), call its copy
        // routine and return; otherwise continue at "next<i>" with the following pair. A null method stands
        // for the runtime's byte copy. i numbers the pairs to keep the LLVM names unique.
        int i = 0;
        foreach (var (pair, method) in arrayCopies)
        {
            output.AppendLine(
                $"  %source{i} = call i32 @ha_object_type_equals(ptr %source, ptr {TypeInfo(pair.Source)})\n  %target{i} = call i32 @ha_object_type_equals(ptr %target, ptr {TypeInfo(pair.Target)})\n  %both{i} = and i32 %source{i}, %target{i}\n  %match{i} = icmp ne i32 %both{i}, 0\n  br i1 %match{i}, label %copy{i}, label %next{i}\ncopy{i}:\n  call void @{(method == null ? "ha_array_copy" : method.Symbol)}(ptr %ctx, ptr %source, i32 %si, ptr %target, i32 %ti, i32 %count)\n  ret void\nnext{i}:"
            );
            i++;
        }
        // No pair matched: throw ArrayTypeMismatchException (ha_array_mismatch is emitted in ArraySafety.cs).
        output.AppendLine("  call void @ha_array_mismatch(ptr %ctx)\n  ret void\n}");
    }
}
