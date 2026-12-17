// Type relations and virtual dispatch for the compiler's own ("legacy") type model.
//
// This part of AotCompiler answers questions about CliType values that need the assembly metadata: what the
// base type is, whether one type is assignable to another (Accepts), what two types have in common (CommonType,
// used by the IL verifier where control-flow paths join), and which fields of a layout hold object references
// (ReferencePaths, used for the garbage collector's reference offset tables).
//
// It also owns virtual and interface dispatch. The generated firmware has no vtables: for every reachable
// virtual method the compiler collects the concrete receiver types that can occur (DiscoverDispatch) and emits
// one `<symbol>_dispatch` function that compares the receiver's runtime type descriptor against each of them
// and calls the matching implementation (EmitDispatch). ResolveOverride and VirtualSlotRoot are the legacy
// override search; ResolverBridge.cs cross-checks their answer against the .NET type system resolver.
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// The default message of an exception class defined in the assembly, in the wording the .NET runtime uses.
    /// The text is registered as a string literal when the class layout is built.
    /// </summary>
    private string ExceptionTypeMessage(CliType type) =>
        "Exception of type '" + TypeName(type.Definition) + "' was thrown.";

    /// <summary>
    /// Number of base types above <paramref name="type"/> as reported by <see cref="Parent"/>. The emitter sorts
    /// layouts by this depth so that a base struct is declared before the structs that embed it.
    /// </summary>
    private int InheritanceDepth(CliType type) => Parent(type) is { } parent ? 1 + InheritanceDepth(parent) : 0;

    /// <summary>
    /// The <see cref="CliType"/> of a type defined in the compiled assembly, without generic arguments.
    /// With the object profile enabled the signature provider classifies the definition, so delegates and enums
    /// get their special representation; without it only the value/reference distinction is made.
    /// </summary>
    /// <param name="typeHandle">Handle of the type definition.</param>
    internal CliType DefinedType(TypeDefinitionHandle typeHandle) =>
        !objects
            ? new(IsValueType(typeHandle) ? TypeKind.ValueType : TypeKind.Reference, typeHandle)
            : signatures.GetTypeFromDefinition(
                metadata,
                typeHandle,
                (byte)(IsValueType(typeHandle) ? SignatureTypeKind.ValueType : SignatureTypeKind.Class)
            );

    /// <summary>
    /// Whether the type definition <paramref name="typeHandle"/> is a struct, that is, its base type is a reference to
    /// System.ValueType. Enums derive from System.Enum and are not matched here.
    /// </summary>
    private bool IsValueType(TypeDefinitionHandle typeHandle)
    {
        var baseType = metadata.GetTypeDefinition(typeHandle).BaseType;
        return baseType.Kind == HandleKind.TypeReference
            && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)baseType).Namespace) == "System"
            && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)baseType).Name) == "ValueType";
    }

    /// <summary>Whether the type definition <paramref name="typeHandle"/> is an interface.</summary>
    internal bool IsInterface(TypeDefinitionHandle typeHandle) =>
        (metadata.GetTypeDefinition(typeHandle).Attributes & TypeAttributes.Interface) != 0;

    /// <summary>
    /// The base type of <paramref name="type"/> in the compiler's model, or null when the walk up the hierarchy
    /// ends here. Generic arguments of the base are substituted from the arguments of <paramref name="type"/>.
    /// </summary>
    internal CliType? Parent(CliType type)
    {
        // Built-in exception kinds have no metadata definition (their hierarchy is in ExceptionTypes), and
        // structs are not followed to System.ValueType.
        if (type.Kind is TypeKind.Exception or TypeKind.ValueType)
            return null;
        // Every delegate is modelled as deriving directly from Object.
        if (type.Kind == TypeKind.Delegate)
            return CliType.Object;
        // Built-in types without a local definition (Object, String, arrays, boxes) have no modelled base.
        if (type.Definition.IsNil)
            return null;
        var parent = metadata.GetTypeDefinition(type.Definition).BaseType;
        // A nil base handle occurs for interfaces.
        return parent.IsNil
            ? null
            : parent.Kind switch
            {
                // Base defined in this assembly and not generic.
                HandleKind.TypeDefinition => DefinedType((TypeDefinitionHandle)parent),
                // Generic base such as Base<T>: decode it with this type's own generic arguments.
                HandleKind.TypeSpecification => metadata
                    .GetTypeSpecification((TypeSpecificationHandle)parent)
                    .DecodeSignature(signatures, TypeContext(type)),
                // Base named by reference: a built-in type such as System.Object or System.Exception.
                HandleKind.TypeReference => signatures.GetTypeFromReference(
                    metadata,
                    (TypeReferenceHandle)parent,
                    (byte)SignatureTypeKind.Class
                ),
                _ => throw new CompilationException("Unsupported base type"),
            };
    }

    /// <summary>
    /// Decodes one entry of a type's interface list into a <see cref="CliType"/>.
    /// </summary>
    /// <param name="handle">The Interface handle of an InterfaceImpl row.</param>
    /// <param name="owner">The implementing type; its generic arguments close a generic interface.</param>
    private CliType ImplementedInterface(EntityHandle handle, CliType owner) =>
        handle.Kind switch
        {
            // Non-generic interface defined in this assembly.
            HandleKind.TypeDefinition => DefinedType((TypeDefinitionHandle)handle),
            // Generic interface instantiation such as IList<T>, closed with the owner's arguments.
            HandleKind.TypeSpecification => metadata
                .GetTypeSpecification((TypeSpecificationHandle)handle)
                .DecodeSignature(signatures, TypeContext(owner)),
            // Normalized library IL can retain a TypeRef to a profile interface
            // whose definition is now in the merged image. Resolve that identity
            // exactly as for signatures; never treat an arbitrary box as assignable.
            HandleKind.TypeReference => signatures.GetTypeFromReference(
                metadata,
                (TypeReferenceHandle)handle,
                (byte)SignatureTypeKind.Class
            ),
            _ => throw new CompilationException("Unsupported interface metadata handle"),
        };

    /// <summary>
    /// Whether a value of type <paramref name="actual"/> may be stored where <paramref name="expected"/> is
    /// required (assignment compatibility). Extends <see cref="CliType.Accepts"/>, which needs no metadata, with
    /// the rules that do: generic variance, array covariance, boxed values, interfaces and base classes.
    /// </summary>
    internal bool Accepts(CliType expected, CliType actual)
    {
        // Assembly metadata in which a type derives from itself, directly or through other types, would make
        // the rules below recurse without end. Valid metadata stays far below this depth.
        if (++acceptsDepth > MaxTypeRelationDepth)
        {
            acceptsDepth = 0;
            throw new CompilationException(
                $"Type relations nest deeper than {MaxTypeRelationDepth}: {expected} and {actual}; the metadata may be cyclic"
            );
        }
        try
        {
            return AcceptsCore(expected, actual);
        }
        finally
        {
            if (acceptsDepth > 0)
                acceptsDepth--;
        }
    }

    /// <summary>The nesting limit of <see cref="Accepts(CliType, CliType)"/> and of base-class walks.</summary>
    private const int MaxTypeRelationDepth = 1024;

    /// <summary>Current nesting of <see cref="Accepts(CliType, CliType)"/>.</summary>
    private int acceptsDepth;

    /// <summary>The rules of <see cref="Accepts(CliType, CliType)"/>, without the depth check.</summary>
    private bool AcceptsCore(CliType expected, CliType actual)
    {
        // Rules that need no metadata: same stack type, null, Object, built-in exception hierarchy.
        if (expected.Accepts(actual))
            return true;
        // Generic variance: two instantiations of the same interface or delegate definition. Each pair of type
        // arguments must be identical, or both be reference types that are assignable in the direction the
        // parameter's variance allows (covariant "out": expected accepts actual; contravariant "in": reversed).
        if (
            !expected.Definition.IsNil
            && expected.Definition == actual.Definition
            && (IsInterface(expected.Definition) || expected.Kind == TypeKind.Delegate)
            && expected.GenericArguments is { } wanted
            && actual.GenericArguments is { } supplied
            && wanted.Length == supplied.Length
        )
        {
            // index walks the type arguments in step with the generic parameters of the definition.
            bool valid = true;
            int index = 0;
            foreach (var handle in metadata.GetTypeDefinition(expected.Definition).GetGenericParameters())
            {
                var variance =
                    metadata.GetGenericParameter(handle).Attributes & GenericParameterAttributes.VarianceMask;
                // The definition declares more parameters than the instantiation supplies.
                if (index >= wanted.Length)
                {
                    valid = false;
                    break;
                }
                var target = wanted[index];
                var source = supplied[index++];
                if (target == source)
                    continue;
                // Different arguments: variance applies to reference types only, and an invariant parameter
                // (the final "true") never converts.
                if (
                    !target.IsReference
                    || !source.IsReference
                    || (
                        variance == GenericParameterAttributes.Covariant ? !Accepts(target, source)
                        : variance == GenericParameterAttributes.Contravariant ? !Accepts(source, target)
                        : true
                    )
                )
                {
                    valid = false;
                    break;
                }
            }
            if (valid && index == wanted.Length)
                return true;
        }
        // Array to array (identical element types were already accepted above): elements of the same integer
        // width, or covariance between reference element types.
        if (expected.Kind == TypeKind.Array && actual.Kind == TypeKind.Array)
            return ReducedArrayElement(expected.Element!, actual.Element!)
                || expected.Element!.IsReference
                    && actual.Element!.IsReference
                    && Accepts(expected.Element, actual.Element);
        // System.ValueType accepts any boxed value and a System.Enum reference.
        if (expected == CliType.ValueTypeBase && actual.Kind == TypeKind.Boxed)
            return true;
        if (expected == CliType.ValueTypeBase && actual == CliType.EnumBase)
            return true;
        // System.Enum accepts a box only when the boxed value is an enum.
        if (expected == CliType.EnumBase && actual.Kind == TypeKind.Boxed)
            return actual.Element!.IsEnum;
        // An array assigned to one of the collection interfaces that single-dimensional arrays implement.
        // The interfaces are recognized by the name of their definition in the compiled assembly.
        if (actual.Kind == TypeKind.Array && !expected.Definition.IsNil && IsInterface(expected.Definition))
        {
            var definition = metadata.GetTypeDefinition(expected.Definition);
            string ns = metadata.GetString(definition.Namespace),
                name = metadata.GetString(definition.Name);
            // Non-generic collection interfaces accept every array.
            if (ns == "System.Collections" && name is "IEnumerable" or "ICollection" or "IList")
                return true;
            // Generic collection interfaces accept T[] when their argument relates to T as an array element
            // would: identical, same integer width, or reference covariance.
            if (
                ns == "System.Collections.Generic"
                && name
                    is "IEnumerable`1"
                        or "ICollection`1"
                        or "IList`1"
                        or "IReadOnlyCollection`1"
                        or "IReadOnlyList`1"
            )
                return expected.GenericArguments is { Length: 1 } args
                    && (
                        args[0] == actual.Element
                        || ReducedArrayElement(args[0], actual.Element!)
                        || args[0].IsReference && actual.Element!.IsReference && Accepts(args[0], actual.Element)
                    );
        }
        // A boxed value is assignable only to the interfaces its value type implements. Object, ValueType and
        // Enum were handled above.
        if (actual.Kind == TypeKind.Boxed)
        {
            // value: the value type inside the box.
            var value = actual.Element!;
            // System.IDisposable is a built-in type without a local definition and has its own test.
            if (expected == CliType.Disposable)
                return ImplementsDisposable(value);
            if (!expected.Definition.IsNil && IsInterface(expected.Definition) && !value.Definition.IsNil)
                return metadata
                    .GetTypeDefinition(value.Definition)
                    .GetInterfaceImplementations()
                    .Any(implementationHandle =>
                    {
                        var implemented = metadata.GetInterfaceImplementation(implementationHandle).Interface;
                        var type = ImplementedInterface(implemented, value);
                        return Accepts(expected, type);
                    });
            return false;
        }
        // Reference type assigned to the built-in System.IDisposable.
        if (expected == CliType.Disposable && actual.IsReference)
            return ImplementsDisposable(actual);
        // What remains is class inheritance and interface implementation, which need a local definition of the
        // actual type to inspect.
        if (!expected.IsReference || !actual.IsReference || actual.Definition.IsNil)
            return false;
        // Interfaces listed by the actual type itself. The recursive call also covers interfaces inherited by
        // those interfaces and variant instantiations.
        if (!expected.Definition.IsNil && IsInterface(expected.Definition))
            foreach (
                var implementationHandle in metadata.GetTypeDefinition(actual.Definition).GetInterfaceImplementations()
            )
            {
                var implemented = metadata.GetInterfaceImplementation(implementationHandle).Interface;
                var interfaceType = ImplementedInterface(implemented, actual);
                if (Accepts(expected, interfaceType))
                    return true;
            }
        // Otherwise try the base class, which repeats all of the above one level up.
        return Parent(actual) is { } parent && Accepts(expected, parent);
    }

    /// <summary>
    /// Whether two different array element types are interchangeable because they are integers of the same
    /// width that differ at most in signedness (for example int[] and uint[]), as the CLI allows for arrays.
    /// Boolean, Char and floating-point elements are never matched here.
    /// </summary>
    private static bool ReducedArrayElement(CliType expected, CliType actual)
    {
        // Native integers pair only with native integers of the same width, never with Int32 or Int64.
        if (expected.IsNativeInteger || actual.IsNativeInteger)
            return expected.IsNativeInteger && actual.IsNativeInteger && expected.Bits == actual.Bits;
        // Width in bits of a fixed-size integer kind; 0 for every kind that takes no part in this rule.
        int Width(CliType type) =>
            type.Kind switch
            {
                TypeKind.Byte or TypeKind.SByte => 8,
                TypeKind.Int16 or TypeKind.UInt16 => 16,
                TypeKind.Int32 or TypeKind.UInt32 => 32,
                TypeKind.Int64 or TypeKind.UInt64 => 64,
                _ => 0,
            };
        int width = Width(expected);
        return width != 0 && width == Width(actual);
    }

    /// <summary>
    /// The most specific type that accepts both <paramref name="a"/> and <paramref name="b"/>. The IL verifier
    /// uses it to merge the types of an evaluation-stack slot where two control-flow paths join.
    /// </summary>
    internal CliType CommonType(CliType a, CliType b)
    {
        // One of the two already accepts the other.
        if (Accepts(a, b))
            return a;
        if (Accepts(b, a))
            return b;
        // Boxes of two different enum types meet at System.Enum.
        if (a.Kind == TypeKind.Boxed && a.Element!.IsEnum && b.Kind == TypeKind.Boxed && b.Element!.IsEnum)
            return CliType.EnumBase;
        // Nearest base class of a that also accepts b.
        int level = 0;
        for (var parent = Parent(a); parent != null; parent = Parent(parent))
        {
            if (++level > MaxTypeRelationDepth)
                throw new CompilationException(
                    $"The base classes of {a} nest deeper than {MaxTypeRelationDepth}; the metadata may be cyclic"
                );
            if (Accepts(parent, b))
                return parent;
        }
        // Unrelated built-in exceptions meet at System.Exception; everything else meets at Object.
        return a.Kind == TypeKind.Exception && b.Kind == TypeKind.Exception ? CliType.Exception : CliType.Object;
    }

    /// <summary>
    /// Enumerates every object reference stored in an instance of <paramref name="layout"/>, including those in
    /// base classes and in nested structs. Each result is a path of LLVM struct element indices, usable as the
    /// index list of a getelementptr; the emitter turns the paths into the byte offsets that the garbage
    /// collector scans.
    /// </summary>
    private IEnumerable<int[]> ReferencePaths(ClassLayout layout)
    {
        // Element 0 of a class struct is its base. A base class defined in the assembly is embedded there, so
        // its paths are prefixed with 0.
        if (layout.Base is { Definition.IsNil: false } parent)
            foreach (var path in ReferencePaths(Layout(parent)))
                yield return new[] { 0 }.Concat(path).ToArray();
        // A class deriving directly from a built-in exception embeds %ha_exception. Its elements 1 to 3 are the
        // message, inner exception and parameter name references (HaException in the runtime header).
        if (layout.Base?.Kind == TypeKind.Exception)
            for (int i = 1; i <= 3; i++)
                yield return [0, i];
        foreach (var field in layout.Fields)
        {
            // A reference field is a path of its own; a struct field contributes its inner paths.
            if (field.Type.IsReference)
                yield return [field.Index];
            else if (field.Type.Kind == TypeKind.ValueType)
                foreach (var path in ReferencePaths(Layout(field.Type)))
                    yield return new[] { field.Index }.Concat(path).ToArray();
        }
    }

    /// <summary>
    /// The LLVM operand (a global name or a constant expression) that points to the runtime type descriptor
    /// (%ha_type_info, HaType in the runtime) of <paramref name="type"/>. Generated code passes it to the
    /// allocator and to type checks such as ha_object_type_equals.
    /// </summary>
    private string TypeInfo(CliType type) =>
        // Delegates: a delegate type defined in the assembly has a generated descriptor. The two built-in
        // delegates have descriptors in the C runtime; Token 0 is System.Action, the other is the GPIO
        // PinChangeEventHandler (CliType.Action and CliType.PinCallback).
        type.Kind == TypeKind.Delegate
            ? (
                !type.Definition.IsNil ? "@" + DelegateDescriptor(type)
                : type.Token == 0 ? "@ha_action_type"
                : "@ha_pin_callback_type"
            )
        // A boxed value: the descriptor of the box object (emitted by EmitBoxingGlobals).
        : type.Kind == TypeKind.Boxed ? "@" + BoxSymbol(type.Element!) + "_info"
        // An unboxed primitive or enum: the descriptor of the bare value.
        : Boxable(type) && type.Kind != TypeKind.ValueType ? "@" + ValueSymbol(type) + "_info"
        // A built-in exception: one entry of the runtime's table of 19 exception descriptors. Token is the
        // 1-based exception kind (see ExceptionTypes).
        : type.Kind == TypeKind.Exception
            ? $"getelementptr ([19 x %ha_type_info], ptr @ha_exception_types, i32 0, i32 {type.Token - 1})"
        : type == CliType.String ? "@ha_string_type"
        // Arrays: the descriptor name registered for this array type in the arrays table.
        : type.Kind == TypeKind.Array ? "@" + arrays[type]
        : type == CliType.Object ? "@ha_base_object_info"
        // A class or struct defined in the assembly.
        : "@" + Layout(type).Symbol + "_info";

    /// <summary>Whether the method is declared abstract and therefore has no body to compile.</summary>
    private bool IsAbstract(MethodModel method) =>
        (metadata.GetMethodDefinition(method.Handle).Attributes & MethodAttributes.Abstract) != 0;

    /// <summary>Whether the method is declared virtual (this includes interface methods and overrides).</summary>
    private bool IsVirtual(MethodModel method) =>
        (metadata.GetMethodDefinition(method.Handle).Attributes & MethodAttributes.Virtual) != 0;

    /// <summary>
    /// The dispatch table of each discovered virtual method, keyed by <see cref="MethodModel.Identity"/>: for
    /// every concrete receiver type that can reach the method, the implementation that runs for that type.
    /// </summary>
    private readonly Dictionary<MethodDefinitionHandle, List<(CliType Type, MethodModel Implementation)>> dispatch = [];

    /// <summary>
    /// Fills <see cref="dispatch"/> for every virtual method discovered so far. Resolving an implementation can
    /// discover further methods, layouts and boxed types, which in turn can add dispatch targets and receiver
    /// types, so the pass repeats until none of those three sets grows.
    /// </summary>
    private void DiscoverDispatch()
    {
        bool changed;
        do
        {
            // Sizes before this round, compared afterwards to detect growth.
            int count = methods.Count;
            int layoutCount = layouts.Count,
                boxCount = boxedValues.Count;
            // Virtual methods called through an object reference. A method whose receiver is a managed pointer
            // is an instance method of a struct and gets no dispatcher of its own.
            var targets = methods.Values.Where(method => IsVirtual(method) && !method.Arguments[0].IsByRef).ToArray();
            // Every type an object can have at run time: classes, boxed values and arrays.
            var concrete = ReferenceCandidates().ToArray();
            foreach (var target in targets)
            {
                if (!dispatch.TryGetValue(target.Identity, out var entries))
                    dispatch.Add(target.Identity, entries = []);
                foreach (var type in concrete)
                {
                    // Skip types that cannot be the receiver and types already resolved in an earlier round.
                    if (!Accepts(target.Arguments[0], type) || entries.Any(entry => entry.Type == type))
                        continue;
                    // Array receivers are resolved by ResolveArrayInterface (ArrayInterfaces.cs). For a box the
                    // implementation is looked up on the value type inside it.
                    var implementation =
                        type.Kind == TypeKind.Array
                            ? ResolveArrayInterface(type, target)
                            : ResolveImplementation(type.Kind == TypeKind.Boxed ? type.Element! : type, target);
                    entries.Add((type, implementation));
                }
            }
            // Other per-type tables that depend on the same set of concrete types and can also discover methods.
            DiscoverDisposers();
            DiscoverObjectEquality();
            DiscoverEnumStrings();
            changed = methods.Count != count || layouts.Count != layoutCount || boxedValues.Count != boxCount;
        } while (changed);
    }

    /// <summary>
    /// Legacy override search: finds the method definition that runs when the virtual or interface method
    /// <paramref name="target"/> is called on an object of type <paramref name="type"/>. Walks from the type up
    /// through its base classes and, at each level, tries explicit implementations first and then methods
    /// matching by name and signature.
    /// </summary>
    /// <param name="type">Concrete receiver type (for a box, the value type inside it).</param>
    /// <param name="target">The declared method; Arguments[0] is the receiver type it was declared for.</param>
    /// <returns>The implementing method, or the target itself when it has a body and nothing overrides it.</returns>
    private MethodDefinitionHandle ResolveOverride(CliType type, MethodModel target)
    {
        for (var current = type; current != null && !current.Definition.IsNil; current = Parent(current))
        {
            var typeDefinition = metadata.GetTypeDefinition(current.Definition);
            // A MethodImpl row maps a declared method (MethodDeclaration) to the body implementing it (MethodBody).
            // An implementation that names the method itself wins over one found by name: a collection also
            // implements the IEnumerable of the reference library, which has the same name and signature.
            foreach (var implementationHandle in typeDefinition.GetMethodImplementations())
            {
                var methodImplementation = metadata.GetMethodImplementation(implementationHandle);
                if (
                    methodImplementation.MethodDeclaration == target.Handle
                    && methodImplementation.MethodBody.Kind == HandleKind.MethodDefinition
                )
                    return (MethodDefinitionHandle)methodImplementation.MethodBody;
            }
            // Second pass: explicit implementations whose declaration is a member reference, as is the case
            // for a method of a generic interface instantiation. The reference must have the target's name,
            // its owner must decode to exactly the target's receiver type, and its signature must match.
            foreach (var implementationHandle in typeDefinition.GetMethodImplementations())
            {
                var methodImplementation = metadata.GetMethodImplementation(implementationHandle);
                if (
                    methodImplementation.MethodDeclaration.Kind == HandleKind.MemberReference
                    && methodImplementation.MethodBody.Kind == HandleKind.MethodDefinition
                )
                {
                    var declaration = metadata.GetMemberReference(
                        (MemberReferenceHandle)methodImplementation.MethodDeclaration
                    );
                    if (
                        declaration.Parent.Kind
                            is HandleKind.TypeDefinition
                                or HandleKind.TypeSpecification
                                or HandleKind.TypeReference
                        && metadata.GetString(declaration.Name)
                            == metadata.GetString(metadata.GetMethodDefinition(target.Handle).Name)
                        && ResolveOwner(declaration.Parent, TypeContext(current)) is { } declarationOwner
                        && declarationOwner == target.Arguments[0]
                    )
                    {
                        // Decode the declared signature with the interface's type arguments so that it is
                        // comparable with the target's already substituted signature.
                        var signature = declaration.DecodeMethodSignature(
                            signatures,
                            new GenericContext(declarationOwner.GenericArguments ?? [], target.Generic.Methods)
                        );
                        if (
                            signature.ParameterTypes.SequenceEqual(target.Signature.ParameterTypes)
                            && signature.ReturnType == target.Signature.ReturnType
                        )
                            return (MethodDefinitionHandle)methodImplementation.MethodBody;
                    }
                }
            }
            // Third pass: methods of this class with the target's name, generic arity and signature.
            foreach (var methodHandle in typeDefinition.GetMethods())
            {
                var methodDefinition = metadata.GetMethodDefinition(methodHandle);
                if (
                    metadata.GetString(methodDefinition.Name)
                    != metadata.GetString(metadata.GetMethodDefinition(target.Handle).Name)
                )
                    continue;
                if (methodDefinition.GetGenericParameters().Count != target.Generic.Methods.Length)
                    continue;
                var candidateSignature = methodDefinition.DecodeSignature(
                    signatures,
                    new GenericContext(current.GenericArguments ?? [], target.Generic.Methods)
                );
                if (
                    candidateSignature.ParameterTypes.SequenceEqual(target.Signature.ParameterTypes)
                    && candidateSignature.ReturnType == target.Signature.ReturnType
                    && (methodDefinition.Attributes & MethodAttributes.Static) == 0
                    && (methodDefinition.Attributes & MethodAttributes.Abstract) == 0
                )
                {
                    // A matching instance method with a body is the implementation when the target is an
                    // interface method (implicit implementation), when it is the target itself, or when it is
                    // a virtual method occupying the same virtual slot as the target. The slot comparison
                    // rejects a method that hides the target with "new" instead of overriding it.
                    if (
                        IsInterface(target.Arguments[0].Definition)
                        || methodHandle == target.Handle
                        || (
                            (methodDefinition.Attributes & MethodAttributes.Virtual) != 0
                            && VirtualSlotRoot(methodHandle, current, target.Generic.Methods)
                                == VirtualSlotRoot(target.Handle, target.Arguments[0], target.Generic.Methods)
                        )
                    )
                        return methodHandle;
                }
            }
        }
        // Nothing in the hierarchy implements the target. A target with a body of its own (for example a default
        // interface method) is then the implementation.
        if ((metadata.GetMethodDefinition(target.Handle).Attributes & MethodAttributes.Abstract) == 0)
            return target.Handle;
        throw new CompilationException($"Missing implementation of {target.Name} on {type}");
    }

    /// <summary>
    /// The generic context of the class that declares <paramref name="method"/>, as instantiated in the
    /// hierarchy of the receiver type <paramref name="actual"/>. For a receiver Derived : Base&lt;int&gt; and a
    /// method of Base&lt;T&gt; the result carries T = int.
    /// </summary>
    /// <exception cref="CompilationException">The declaring type is not the receiver or one of its bases.</exception>
    private GenericContext OwnerContext(CliType actual, MethodDefinitionHandle method)
    {
        var declaring = metadata.GetMethodDefinition(method).GetDeclaringType();
        for (var type = actual; type != null; type = Parent(type))
            if (type.Definition == declaring)
                return TypeContext(type);
        throw new CompilationException("Method owner is not in the receiver hierarchy");
    }

    /// <summary>
    /// Follows a chain of overrides upwards to the method that introduced the virtual slot. Two virtual methods
    /// with the same root occupy the same slot, so one overrides the other.
    /// </summary>
    /// <param name="method">A virtual method.</param>
    /// <param name="owner">The instantiated type that declares <paramref name="method"/>.</param>
    /// <param name="methodArguments">Type arguments of the method itself when it is generic.</param>
    private MethodDefinitionHandle VirtualSlotRoot(
        MethodDefinitionHandle method,
        CliType owner,
        CliType[]? methodArguments = null
    )
    {
        var definition = metadata.GetMethodDefinition(method);
        // A newslot method starts a slot of its own, whether declared "virtual" or "new virtual".
        if ((definition.Attributes & MethodAttributes.NewSlot) != 0)
            return method;
        methodArguments ??= [];
        var signature = definition.DecodeSignature(
            signatures,
            new GenericContext(owner.GenericArguments ?? [], methodArguments)
        );
        // An override reuses a slot: search the base classes, nearest first, for the virtual method with the
        // same name, generic arity and signature, and continue from that method.
        for (var parent = Parent(owner); parent != null && !parent.Definition.IsNil; parent = Parent(parent))
            foreach (var candidate in metadata.GetTypeDefinition(parent.Definition).GetMethods())
            {
                var candidateDefinition = metadata.GetMethodDefinition(candidate);
                if (
                    (candidateDefinition.Attributes & MethodAttributes.Virtual) == 0
                    || metadata.GetString(candidateDefinition.Name) != metadata.GetString(definition.Name)
                )
                    continue;
                if (candidateDefinition.GetGenericParameters().Count != methodArguments.Length)
                    continue;
                var candidateSignature = candidateDefinition.DecodeSignature(
                    signatures,
                    new GenericContext(parent.GenericArguments ?? [], methodArguments)
                );
                if (
                    candidateSignature.ParameterTypes.SequenceEqual(signature.ParameterTypes)
                    && candidateSignature.ReturnType == signature.ReturnType
                )
                    return VirtualSlotRoot(candidate, parent, methodArguments);
            }
        // No base declares it (the base may be outside the assembly, as with Object.ToString): the method
        // stands as its own root.
        return method;
    }

    /// <summary>
    /// Emits one LLVM function `@&lt;symbol&gt;_dispatch` per entry of <see cref="dispatch"/>. A virtual call site
    /// calls this function instead of a method. It takes the same parameters as the virtual method (%d0 is the
    /// receiver), compares the receiver's runtime type with each known concrete type in turn and forwards the
    /// call to the implementation for the first one that matches.
    /// </summary>
    private void EmitDispatch(StringBuilder output)
    {
        foreach (var (handle, entries) in dispatch)
        {
            var target = methods[handle];
            // The dispatcher's parameters are named %d0, %d1, ... in the order of the method's arguments.
            var parameters = target.Arguments.Select((argumentType, i) => $"{argumentType.Llvm} %d{i}");
            output.AppendLine(
                $"define {target.Signature.ReturnType.Llvm} @{target.Symbol}_dispatch(ptr %ctx, {string.Join(", ", parameters)}) {{\nentry:"
            );
            // i numbers the entries; it makes the labels and temporaries of each test unique.
            int i = 0;
            // Exact dynamic-type checks avoid inherited implementations shadowing overrides.
            foreach (var (type, implementation) in entries)
            {
                // Test: is the receiver exactly this type? Branch to call<i> on a match, else to next<i>.
                output.AppendLine(
                    $"  %match{i} = call i32 @ha_object_type_equals(ptr %d0, ptr {TypeInfo(type)})\n  %ok{i} = icmp ne i32 %match{i}, 0\n  br i1 %ok{i}, label %call{i}, label %next{i}\ncall{i}:"
                );
                // A struct method takes its receiver as a managed pointer, so a boxed receiver is converted to
                // a pointer to the value inside the box.
                string receiver =
                    type.Kind == TypeKind.Boxed ? EmitBoxedReceiver(output, type, "%d0", "dispatch" + i) : "%d0";
                // Forward the remaining arguments unchanged, with the runtime context first.
                var args = implementation
                    .Arguments.Select((argumentType, j) => $"{argumentType.Llvm} {(j == 0 ? receiver : "%d" + j)}")
                    .Prepend("ptr %ctx");
                string call =
                    $"call {implementation.Signature.ReturnType.Llvm} @{implementation.Symbol}({string.Join(", ", args)})";
                output.AppendLine(
                    target.Signature.ReturnType == CliType.Void
                        ? $"  {call}\n  ret void"
                        : $"  %result{i} = {call}\n  ret {target.Signature.ReturnType.Llvm} %result{i}"
                );
                output.AppendLine($"next{i}:");
                ++i;
            }
            // No known type matched: raise exception kind 12 (InvalidOperationException, HA_EX_INVALID_OPERATION
            // in the runtime) and return a zero value of the return type.
            output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 12)");
            output.AppendLine(
                target.Signature.ReturnType == CliType.Void
                    ? "  ret void\n}"
                    : $"  ret {target.Signature.ReturnType.Llvm} {target.Signature.ReturnType.Zero}\n}}"
            );
        }
    }
}
