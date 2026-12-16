// Resolution of method and field tokens, including generic instantiation.
//
// Generic code is compiled by monomorphization: every distinct combination of a method definition and its type
// arguments (a GenericContext) becomes a separate MethodModel with fully substituted types. This file holds the
// tables that identify those instances and the legacy resolver that turns the metadata token operand of a call
// or field instruction into a method definition plus generic context, or a field definition plus owner type.
//
// ResolveMethod is called once per call site while a method body is discovered (AotCompiler.Discover) and its
// result is stored in callTargets. When a second resolver is configured, the legacy result is cross-checked
// against it in ResolverBridge.cs (BindMethod, CompareResolution).
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Whether <paramref name="type"/> is a number that crosses the boundary to native C code unchanged: a
    /// 32-bit, 64-bit or native-width integer, or a float or double. Used to validate the signatures of native
    /// imports and callbacks.
    /// </summary>
    private static bool NativeScalar(CliType type) =>
        type.IsNativeInteger
        || type.Kind
            is TypeKind.Int32
                or TypeKind.UInt32
                or TypeKind.Int64
                or TypeKind.UInt64
                or TypeKind.Single
                or TypeKind.Double;

    /// <summary>
    /// The LLVM type of an argument in a direct call to an unmarshalled native function. A managed pointer,
    /// which is an { address, owner } pair in managed code, is passed as the bare address.
    /// </summary>
    private static string NativeType(CliType type) => type.IsByRef ? "ptr" : type.Llvm;

    /// <summary>
    /// The method whose body is currently being discovered, verified or emitted. It supplies the generic context
    /// for decoding tokens and the key for <see cref="callTargets"/>. Null until the first method is discovered.
    /// </summary>
    private MethodModel? activeMethod;

    /// <summary>
    /// Every discovered method instance, keyed by its definition and <see cref="GenericContext.Key"/> (the text
    /// of its type arguments), so that the same instantiation is discovered only once.
    /// </summary>
    private readonly Dictionary<(MethodDefinitionHandle, string), MethodModel> instances = [];

    /// <summary>
    /// The resolved target of every call-like instruction (call, callvirt, newobj, ldftn, ldvirtftn), keyed by
    /// the identity of the containing method instance and the IL offset of the instruction.
    /// </summary>
    private readonly Dictionary<(MethodDefinitionHandle, int), MethodModel> callTargets = [];

    /// <summary>
    /// The generic context in which members of <paramref name="type"/> are decoded: its type arguments and no
    /// method type arguments.
    /// </summary>
    private GenericContext TypeContext(CliType type) => new(type.GenericArguments ?? [], []);

    /// <summary>
    /// The instantiated declaring type for a member of <paramref name="definition"/> used in
    /// <paramref name="context"/>: the definition closed over the context's type arguments.
    /// </summary>
    private CliType MethodOwner(TypeDefinitionHandle definition, GenericContext context) =>
        signatures.Construct(DefinedType(definition), context.Types);

    /// <summary>
    /// Resolves the parent of a member reference (the type that declares the referenced method or field) to an
    /// instantiated type with a definition in the compiled assembly.
    /// </summary>
    /// <param name="owner">The Parent handle of a MemberRef row.</param>
    /// <param name="context">Generic context of the code that contains the reference.</param>
    private CliType ResolveOwner(EntityHandle owner, GenericContext context) =>
        owner.Kind switch
        {
            // A bare definition. The context's type arguments are applied only when their number equals the
            // definition's generic parameter count; otherwise the type is used without arguments.
            HandleKind.TypeDefinition => MethodOwner(
                (TypeDefinitionHandle)owner,
                context.Types.Length
                == metadata.GetTypeDefinition((TypeDefinitionHandle)owner).GetGenericParameters().Count
                    ? context
                    : GenericContext.Empty
            ),
            // A generic instantiation such as List<T>: decode it, substituting the context's arguments.
            HandleKind.TypeSpecification => metadata
                .GetTypeSpecification((TypeSpecificationHandle)owner)
                .DecodeSignature(signatures, context),
            // A referenced type, which must map to a local definition.
            HandleKind.TypeReference => ResolveReferenceOwner((TypeReferenceHandle)owner),
            _ => throw new CompilationException("External type has no local implementation"),
        };

    /// <summary>
    /// Resolves a type reference used as a member's owner. Succeeds only for references that
    /// <see cref="Signatures.GetTypeFromReference"/> maps to a definition in the compiled assembly (the profile
    /// contract types); built-in types have no methods or fields to bind to here.
    /// </summary>
    private CliType ResolveReferenceOwner(TypeReferenceHandle handle)
    {
        var type = signatures.GetTypeFromReference(metadata, handle, (byte)SignatureTypeKind.Class);
        var reference = metadata.GetTypeReference(handle);
        return !type.Definition.IsNil
            ? type
            : throw new CompilationException(
                $"External type {metadata.GetString(reference.Namespace)}.{metadata.GetString(reference.Name)} has no local implementation"
            );
    }

    /// <summary>
    /// Resolves the method token of a call-like instruction to the method instance it targets, discovering that
    /// instance if necessary. For a virtual call this is the declared method, not the override that runs.
    /// </summary>
    /// <param name="instruction">
    /// A call, callvirt, newobj, ldftn or ldvirtftn instruction; Operand is the token.
    /// </param>
    /// <param name="caller">The method instance containing the instruction; supplies the generic context.</param>
    private MethodModel ResolveMethod(Instruction instruction, MethodModel caller)
    {
        // Calls that the compiler redirects to a specific helper method, each recognized by its own resolver:
        // runtime type members, array creation from a runtime type, enum and array algorithms, number
        // formatting and parsing, nullable ordering. The first one that recognizes the call decides.
        if (ResolveRuntimeTypeMember(instruction) is { } typeMember)
            return typeMember;
        if (ResolveRuntimeArrayCreation(instruction) is { } runtimeArray)
            return runtimeArray;
        if (ResolveTypeEnumAlgorithm(instruction) is { } typeEnumeration)
            return typeEnumeration;
        if (ResolveFloatingFormat(instruction, caller) is { } floating)
            return floating;
        if (ResolveIntegerFormat(instruction, caller) is { } integerFormat)
            return integerFormat;
        if (ResolveIntegerParse(instruction) is { } integerParse)
            return integerParse;
        if (ResolveEnumAlgorithm(instruction, caller) is { } enumeration)
            return enumeration;
        if (ResolveArrayAlgorithm(instruction, caller) is { } algorithm)
            return algorithm;
        if (ResolveNullableOrder(instruction, caller) is { } order)
            return order;
        // A constrained callvirt of IDisposable.Dispose on a struct binds directly to that struct's Dispose.
        if (ConstrainedDisposalReceiver(caller, instruction) is { } disposable)
            return ConcreteDisposer(disposable);
        // In DotNet mode the second resolver alone decides and the legacy code below is skipped.
        if (resolverMode == MethodResolverMode.DotNet)
            return DiscoverBinding(QueryMethod(instruction, caller));
        // Legacy resolution. The counter is reported in the compilation statistics.
        legacyMethodBindings++;
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // A MethodSpec token is a generic method instantiation: decode its type arguments in the caller's
        // context, then continue with the method it instantiates.
        CliType[] methodArguments = [];
        if (token.Kind == HandleKind.MethodSpecification)
        {
            var methodSpecification = metadata.GetMethodSpecification((MethodSpecificationHandle)token);
            methodArguments = methodSpecification.DecodeSignature(signatures, caller.Generic).ToArray();
            token = methodSpecification.Method;
        }
        // A MemberRef names a method by owner type, name and signature; this is the form used for a method of a
        // generic instantiation or of a referenced type. Find the single definition on the owner that it denotes.
        if (token.Kind == HandleKind.MemberReference)
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)token);
            var owner = ResolveOwner(member.Parent, caller.Generic);
            // The owner's type arguments plus the method's own. The context instantiates both the reference's
            // signature and each candidate's signature so the two can be compared as closed types.
            var context = new GenericContext(owner.GenericArguments ?? [], methodArguments);
            var signature = member.DecodeMethodSignature(signatures, context);
            var candidates = metadata
                .GetTypeDefinition(owner.Definition)
                .GetMethods()
                .Where(candidate =>
                {
                    var candidateDefinition = metadata.GetMethodDefinition(candidate);
                    if (metadata.GetString(candidateDefinition.Name) != metadata.GetString(member.Name))
                        return false;
                    var candidateSignature = candidateDefinition.DecodeSignature(signatures, context);
                    return candidateSignature.Header.IsInstance == signature.Header.IsInstance
                        && candidateSignature.GenericParameterCount == signature.GenericParameterCount
                        && candidateSignature.ParameterTypes.SequenceEqual(signature.ParameterTypes)
                        && candidateSignature.ReturnType == signature.ReturnType;
                })
                .ToArray();
            // Two overloads can become identical after substitution, for example M(T) and M(int) on Owner<int>.
            // The reference's signature blob is written in terms of the open declaration, so comparing the raw
            // blobs byte for byte tells them apart. declarationSelected records that this tie-break was used.
            bool declarationSelected = false;
            if (candidates.Length > 1)
            {
                // Preserve declaration identity before generic substitution.
                byte[] declaration = metadata.GetBlobBytes(member.Signature);
                var exact = candidates
                    .Where(candidate =>
                        metadata
                            .GetBlobBytes(metadata.GetMethodDefinition(candidate).Signature)
                            .SequenceEqual(declaration)
                    )
                    .ToArray();
                if (exact.Length == 1)
                {
                    candidates = exact;
                    declarationSelected = true;
                }
            }
            if (candidates.Length != 1)
                throw new CompilationException("Generic member must resolve to exactly one local method");
            return BindMethod(instruction, caller, candidates[0], context, declarationSelected);
        }
        // What remains must be a direct MethodDef token.
        if (token.Kind != HandleKind.MethodDefinition)
            throw new CompilationException($"Unsupported external method at IL_{instruction.Offset:x4}");
        var methodHandle = (MethodDefinitionHandle)token;
        // A MethodDef token carries no type arguments. When the target is declared by the caller's own type,
        // the call is made within the same instantiation and inherits the caller's type arguments; a method
        // of any other type is taken as non-generic.
        var types =
            metadata.GetMethodDefinition(methodHandle).GetDeclaringType()
            == metadata.GetMethodDefinition(caller.Handle).GetDeclaringType()
                ? caller.Generic.Types
                : [];
        return BindMethod(instruction, caller, methodHandle, new(types, methodArguments));
    }

    /// <summary>
    /// Resolves the field token of a field instruction to the field definition and the instantiated type that
    /// declares it. Depending on the resolver mode the answer comes from the second resolver, or from the legacy
    /// resolver with a cross-check against the second one when it is configured.
    /// </summary>
    /// <param name="instruction">A field instruction in <see cref="activeMethod"/>; Operand is the token.</param>
    private (FieldDefinitionHandle Handle, CliType Owner) ResolveField(Instruction instruction)
    {
        if (resolverMode == MethodResolverMode.DotNet)
            return QueryField(instruction);
        var legacy = ResolveFieldLegacy(instruction);
        // Cross-check: both answers are exported to the resolver's neutral form and compared; a difference
        // raises HA_RESOLVER_MISMATCH. The anonymous object identifies the location in the audit record.
        if (bindingResolver != null)
        {
            var candidate = QueryField(instruction);
            CompareResolution(
                "field",
                new
                {
                    caller = activeMethod?.Symbol,
                    ilOffset = instruction.Offset,
                    token = instruction.Operand,
                },
                ExportField(legacy),
                ExportField(candidate)
            );
        }
        return legacy;
    }

    /// <summary>
    /// Legacy field resolution, the counterpart of the legacy part of <see cref="ResolveMethod"/>.
    /// </summary>
    /// <exception cref="CompilationException">The token does not identify exactly one local field.</exception>
    private (FieldDefinitionHandle Handle, CliType Owner) ResolveFieldLegacy(Instruction instruction)
    {
        legacyFieldBindings++;
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // A direct FieldDef token. As for methods, the owner takes the active method's type arguments only
        // when the field is declared by the active method's own type.
        if (token.Kind == HandleKind.FieldDefinition)
        {
            var fieldHandle = (FieldDefinitionHandle)token;
            var declaring = metadata.GetFieldDefinition(fieldHandle).GetDeclaringType();
            var context =
                activeMethod != null
                && metadata.GetMethodDefinition(activeMethod.Handle).GetDeclaringType() == declaring
                    ? activeMethod.Generic
                    : GenericContext.Empty;
            return (fieldHandle, MethodOwner(declaring, context));
        }
        // A MemberRef: a field named through its owner type, as for a generic instantiation. Resolve the owner
        // and look the field up by name alone; the owner must declare exactly one field of that name.
        if (token.Kind == HandleKind.MemberReference)
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)token);
            var owner = ResolveOwner(member.Parent, activeMethod?.Generic ?? GenericContext.Empty);
            var fields = metadata
                .GetTypeDefinition(owner.Definition)
                .GetFields()
                .Where(fieldHandle =>
                    metadata.GetString(metadata.GetFieldDefinition(fieldHandle).Name) == metadata.GetString(member.Name)
                )
                .ToArray();
            if (fields.Length == 1)
                return (fields[0], owner);
        }
        throw new CompilationException("Unresolved field");
    }
}
