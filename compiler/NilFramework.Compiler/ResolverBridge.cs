// The bridge between the compiler and the second binding resolver (contract in MetadataBinding.cs).
//
// The compiler resolves method tokens, field tokens and virtual dispatch with its own ("legacy") code. A second
// resolver, built on the .NET type system, answers the same questions independently. This file
//   - converts between the compiler's CliType and the resolver's BindingType (ExportBindingType,
//     ImportBindingType),
//   - sends the queries (QueryMethod, QueryField, ResolveImplementation, ResolverDisposer,
//     ResolveEqualityOverride) and validates what comes back,
//   - according to MethodResolverMode, uses the legacy answer, the resolver's answer, or both with a comparison
//     that fails the compilation with HA_RESOLVER_MISMATCH when they differ,
//   - records every query in bindingAudit, which is written to the debug map.
//
// In every method below "legacy" is the compiler's own answer and "candidate" (key "dotnet" in the audit) is the
// second resolver's answer.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text.Json;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Serializer options for comparing and printing bindings. Two bindings are considered equal when their JSON
    /// text is equal. The nesting depth limit is raised from the serializer's default of 64 to 16384.
    /// </summary>
    private static readonly JsonSerializerOptions BindingJson = new() { MaxDepth = 16384 };

    /// <summary>The second resolver; null in <see cref="MethodResolverMode.Legacy"/> mode.</summary>
    private IMethodBindingResolver? bindingResolver;

    /// <summary>Which resolver decides and whether the two are compared.</summary>
    private MethodResolverMode resolverMode;

    /// <summary>One anonymous record per resolver query, exported in the debug map under "checks".</summary>
    private readonly List<object> bindingAudit = [];

    /// <summary>
    /// How many method references the legacy resolver could only settle by comparing raw signature blobs
    /// (see ResolveMethod). Reported in the debug map.
    /// </summary>
    private int declarationSignatureSelections;

    /// <summary>
    /// Converts a compiler type to the resolver's neutral description.
    /// </summary>
    /// <exception cref="CompilationException">The type has no counterpart in the resolver contract.</exception>
    private BindingType ExportBindingType(CliType type)
    {
        // An enum is modelled as its underlying integer with the definition encoded in Token; the resolver
        // needs the enum type itself.
        if (type.IsEnum)
            return new("Local", MetadataTokens.GetToken(type.EnumDefinition));
        // Any type defined in the assembly, with its generic arguments.
        if (!type.Definition.IsNil)
            return new(
                "Local",
                MetadataTokens.GetToken(type.Definition),
                Arguments: type.GenericArguments?.Select(ExportBindingType).ToArray()
            );
        if (type.Kind == TypeKind.Array)
            return new("Array", Element: ExportBindingType(type.Element!));
        if (type.IsByRef)
            return new("ByRef", Element: ExportBindingType(type.Element!));
        // Built-in types are exported by name. Kinds whose enum member name equals the System type name
        // (String, Int32, ...) use it directly; null marks a kind that cannot be exported.
        string? name =
            type == CliType.Disposable
                ? "IDisposable"
                : type.Kind switch
                {
                    TypeKind.Reference when type == CliType.Object => "Object",
                    TypeKind.NativeInt => "IntPtr",
                    TypeKind.NativeUInt => "UIntPtr",
                    TypeKind.ValueTypeBase => "ValueType",
                    TypeKind.EnumBase => "Enum",
                    TypeKind.ArrayBase => "Array",
                    TypeKind.Exception => ExceptionTypes.Name(type.Token),
                    TypeKind.Delegate when type == CliType.Action => "Action",
                    TypeKind.Delegate when type == CliType.PinCallback => "System.Device.Gpio.PinChangeEventHandler",
                    TypeKind.String
                    or TypeKind.Int32
                    or TypeKind.UInt32
                    or TypeKind.Int64
                    or TypeKind.UInt64
                    or TypeKind.Boolean
                    or TypeKind.Char
                    or TypeKind.Byte
                    or TypeKind.SByte
                    or TypeKind.Int16
                    or TypeKind.UInt16
                    or TypeKind.Single
                    or TypeKind.Double
                    or TypeKind.Void => type.Kind.ToString(),
                    _ => null,
                };
        if (name == null)
            throw new CompilationException("Unsupported target type in resolver context: " + type);
        // Names without a namespace belong to System; the GPIO delegate name is already qualified.
        return new("System", SystemName: name.Contains('.') ? name : "System." + name);
    }

    /// <summary>
    /// Converts a type description received from the resolver back to a compiler type, the inverse of
    /// <see cref="ExportBindingType"/>. The resolver's output is not trusted: every structural property is
    /// checked and a violation is a compilation error.
    /// </summary>
    /// <param name="depth">Nesting level of the recursion, limited to 4096.</param>
    private CliType ImportBindingType(BindingType value, int depth = 0)
    {
        if (depth > 4096)
            throw new CompilationException("Resolver returned an excessively nested type");
        // Arrays and managed pointers are built through the signature provider, which applies the same
        // restrictions as for types read from metadata.
        if (value.Kind is "Array" or "ByRef")
        {
            if (value.Element == null)
                throw new CompilationException("Resolver returned an incomplete element type");
            var element = ImportBindingType(value.Element, depth + 1);
            return value.Kind == "Array" ? signatures.GetSZArrayType(element) : signatures.GetByReferenceType(element);
        }
        // A type defined in the assembly: the token must be a TypeDef and the number of arguments must equal
        // the definition's generic parameter count. DefinedType maps an enum definition back to its integer
        // representation.
        if (value.Kind == "Local")
        {
            var token = MetadataTokens.EntityHandle(value.DefinitionToken);
            if (token.Kind != HandleKind.TypeDefinition)
                throw new CompilationException("Resolver returned a non-local type token");
            var type = DefinedType((TypeDefinitionHandle)token);
            var arguments = (value.Arguments ?? [])
                .Select(argument => ImportBindingType(argument, depth + 1))
                .ToArray();
            if (
                metadata.GetTypeDefinition((TypeDefinitionHandle)token).GetGenericParameters().Count != arguments.Length
            )
                throw new CompilationException("Resolver returned an invalid type instantiation arity");
            return signatures.Construct(type, arguments);
        }
        if (value.Kind != "System")
            throw new CompilationException("Resolver returned an unsupported target type kind: " + value.Kind);
        // Built-in types by name. The last pattern accepts the built-in exception classes: name[7..] strips
        // the "System." prefix.
        return value.SystemName switch
        {
            "System.Object" => CliType.Object,
            "System.String" => CliType.String,
            "System.Array" => CliType.ArrayBase,
            "System.Enum" => CliType.EnumBase,
            "System.ValueType" => CliType.ValueTypeBase,
            "System.IDisposable" => CliType.Disposable,
            "System.Action" => CliType.Action,
            "System.Device.Gpio.PinChangeEventHandler" => CliType.PinCallback,
            "System.Void" => CliType.Void,
            "System.Boolean" => CliType.Boolean,
            "System.Char" => CliType.Char,
            "System.Byte" => CliType.Byte,
            "System.SByte" => CliType.SByte,
            "System.Int16" => CliType.Int16,
            "System.UInt16" => CliType.UInt16,
            "System.Int32" => CliType.Int32,
            "System.UInt32" => CliType.UInt32,
            "System.IntPtr" => CliType.Native(pointerBits),
            "System.UIntPtr" => CliType.Native(pointerBits, true),
            "System.Int64" => CliType.Int64,
            "System.UInt64" => CliType.UInt64,
            "System.Single" => CliType.Single,
            "System.Double" => CliType.Double,
            { } name when name.StartsWith("System.") && ExceptionTypes.Resolve(name[7..]) is { } exception => exception,
            _ => throw new CompilationException("Resolver type is outside the target profile: " + value.SystemName),
        };
    }

    /// <summary>
    /// Describes a method instance (definition plus generic context) in the resolver's neutral form.
    /// </summary>
    private MethodBinding Binding(MethodDefinitionHandle definition, GenericContext context) =>
        new(
            MetadataTokens.GetToken(definition),
            context.Types.Select(ExportBindingType).ToArray(),
            context.Methods.Select(ExportBindingType).ToArray()
        );

    /// <summary>
    /// Validates a method binding received from the resolver and rebuilds it from the compiler's own types.
    /// The round trip through <see cref="ImportBindingType"/> and <see cref="ExportBindingType"/> brings the
    /// binding into the exact form the legacy side produces, so the two can be compared as JSON text.
    /// </summary>
    /// <exception cref="CompilationException">
    /// The token is not a MethodDef, a type is not importable, or the numbers of type and method arguments do
    /// not equal the generic parameter counts of the declaring type and the method.
    /// </exception>
    private MethodBinding NormalizeBinding(MethodBinding value)
    {
        var token = MetadataTokens.EntityHandle(value.DefinitionToken);
        if (token.Kind != HandleKind.MethodDefinition)
            throw new CompilationException("Resolver returned a non-local method token");
        var definition = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        var context = new GenericContext(
            value.TypeArguments.Select(argument => ImportBindingType(argument)).ToArray(),
            value.MethodArguments.Select(argument => ImportBindingType(argument)).ToArray()
        );
        if (
            metadata.GetTypeDefinition(definition.GetDeclaringType()).GetGenericParameters().Count
                != context.Types.Length
            || definition.GetGenericParameters().Count != context.Methods.Length
        )
            throw new CompilationException("Resolver returned an invalid method instantiation arity");
        return Binding((MethodDefinitionHandle)token, context);
    }

    /// <summary>
    /// Final step of legacy method resolution: takes the method the legacy resolver chose for a call site,
    /// cross-checks it against the second resolver when one is configured, and returns the discovered method
    /// instance.
    /// </summary>
    /// <param name="instruction">The call-like instruction being resolved.</param>
    /// <param name="caller">The method instance containing the instruction.</param>
    /// <param name="definition">The method definition chosen by the legacy resolver.</param>
    /// <param name="context">The generic arguments chosen by the legacy resolver.</param>
    /// <param name="declarationSelected">Whether the choice needed the raw signature tie-break.</param>
    private MethodModel BindMethod(
        Instruction instruction,
        MethodModel caller,
        MethodDefinitionHandle definition,
        GenericContext context,
        bool declarationSelected = false
    )
    {
        if (declarationSelected)
            declarationSignatureSelections++;
        // Legacy mode: nothing to compare with.
        if (bindingResolver == null)
            return Discover(definition, context: context);
        // Ask the second resolver about the same call site and record both answers.
        var legacy = Binding(definition, context);
        var candidate = QueryMethod(instruction, caller);
        bool equal = JsonSerializer.Serialize(legacy, BindingJson) == JsonSerializer.Serialize(candidate, BindingJson);
        bindingAudit.Add(
            new
            {
                caller = caller.Symbol,
                ilOffset = instruction.Offset,
                token = instruction.Operand,
                agreement = equal,
                declarationSelected,
                legacy,
                dotnet = candidate,
            }
        );
        if (resolverMode == MethodResolverMode.Shadow && !equal)
            throw new CompilationException(
                $"HA_RESOLVER_MISMATCH {caller.Name} IL_{instruction.Offset:x4}: legacy={JsonSerializer.Serialize(legacy, BindingJson)}; dotnet={JsonSerializer.Serialize(candidate, BindingJson)}"
            );
        var selected = resolverMode == MethodResolverMode.DotNet ? candidate : legacy;
        return DiscoverBinding(selected);
    }

    /// <summary>
    /// Discovers (or returns the already discovered) method instance that a binding describes.
    /// </summary>
    /// <param name="selected">
    /// A binding that passed <see cref="NormalizeBinding"/> or came from <see cref="Binding"/>.
    /// </param>
    private MethodModel DiscoverBinding(MethodBinding selected) =>
        Discover(
            (MethodDefinitionHandle)MetadataTokens.EntityHandle(selected.DefinitionToken),
            context: new(
                selected.TypeArguments.Select(argument => ImportBindingType(argument)).ToArray(),
                selected.MethodArguments.Select(argument => ImportBindingType(argument)).ToArray()
            )
        );

    /// <summary>
    /// Counters of how often the legacy code resolved a method token, a field token and a dispatch target.
    /// Reported in the debug map.
    /// </summary>
    private int legacyMethodBindings,
        legacyFieldBindings,
        legacyDispatchBindings;

    /// <summary>
    /// Builds the resolver request for the token operand of <paramref name="instruction"/>.
    /// </summary>
    /// <param name="caller">
    /// The method instance containing the instruction. Its declaring type and generic arguments let the
    /// resolver interpret generic parameters in the token. Null sends an empty context.
    /// </param>
    private MethodBindingRequest Request(Instruction instruction, MethodModel? caller) =>
        new(
            instruction.Operand,
            caller == null
                ? 0
                : MetadataTokens.GetToken(metadata.GetMethodDefinition(caller.Handle).GetDeclaringType()),
            caller?.Generic.Types.Select(ExportBindingType).ToArray() ?? [],
            caller?.Generic.Methods.Select(ExportBindingType).ToArray() ?? []
        );

    /// <summary>
    /// Runs a resolver query and converts any exception, from the resolver or from validating its answer, into
    /// a <see cref="CompilationException"/> that starts with <paramref name="location"/>.
    /// </summary>
    private T ResolverCall<T>(string location, Func<T> resolve)
    {
        try
        {
            return resolve();
        }
        catch (Exception exception)
        {
            throw new CompilationException(location + ": .NET resolver rejected binding: " + exception.Message);
        }
    }

    /// <summary>
    /// Asks the second resolver which method the token of a call-like instruction denotes and returns the
    /// validated answer. Precondition: <see cref="bindingResolver"/> is not null.
    /// </summary>
    private MethodBinding QueryMethod(Instruction instruction, MethodModel caller)
    {
        var candidate = ResolverCall($"{caller.Name} IL_{instruction.Offset:x4}", () =>
            NormalizeBinding(bindingResolver!.Resolve(Request(instruction, caller)))
        );
        // In DotNet mode this is the only record of the query; in shadow mode BindMethod records it together
        // with the legacy answer.
        if (resolverMode == MethodResolverMode.DotNet)
            bindingAudit.Add(
                new
                {
                    kind = "method",
                    token = instruction.Operand,
                    dotnet = candidate,
                }
            );
        return candidate;
    }

    /// <summary>
    /// Describes a resolved field in the resolver's neutral form: the field token, its owner type and its type
    /// decoded with the owner's generic arguments.
    /// </summary>
    private FieldBinding ExportField((FieldDefinitionHandle Handle, CliType Owner) field) =>
        new(
            MetadataTokens.GetToken(field.Handle),
            ExportBindingType(field.Owner),
            ExportBindingType(
                metadata.GetFieldDefinition(field.Handle).DecodeSignature(signatures, TypeContext(field.Owner))
            )
        );

    /// <summary>
    /// Asks the second resolver which field the token of a field instruction denotes, in the context of
    /// <see cref="activeMethod"/>, and returns the validated answer. Precondition:
    /// <see cref="bindingResolver"/> is not null.
    /// </summary>
    private (FieldDefinitionHandle Handle, CliType Owner) QueryField(Instruction instruction)
    {
        var result = ResolverCall($"{activeMethod?.Name} IL_{instruction.Offset:x4}", () =>
        {
            var value = bindingResolver!.ResolveField(Request(instruction, activeMethod));
            var handle = MetadataTokens.EntityHandle(value.DefinitionToken);
            if (handle.Kind != HandleKind.FieldDefinition)
                throw new CompilationException("Resolver returned a non-local field token");
            var definition = metadata.GetFieldDefinition((FieldDefinitionHandle)handle);
            // The reported owner must be an instantiation of the type that declares the field.
            var owner = ImportBindingType(value.Owner);
            if (owner.Definition != definition.GetDeclaringType())
                throw new CompilationException("Resolver field owner mismatch");
            // The reported field type must equal the type the compiler decodes for that owner.
            var fieldType = definition.DecodeSignature(signatures, TypeContext(owner));
            if (fieldType != ImportBindingType(value.FieldType))
                throw new CompilationException("Resolver field type mismatch");
            return ((FieldDefinitionHandle)handle, owner);
        });
        if (resolverMode == MethodResolverMode.DotNet)
            bindingAudit.Add(
                new
                {
                    kind = "field",
                    token = instruction.Operand,
                    dotnet = ExportField(result),
                }
            );
        return result;
    }

    /// <summary>
    /// Compares the two resolvers' answers to one question by their JSON text, records the outcome in the audit
    /// and fails the compilation with HA_RESOLVER_MISMATCH when they differ.
    /// </summary>
    /// <param name="kind">What was resolved ("field", "dispatch", "dispose", "objectEquality"); audit label.</param>
    /// <param name="location">A serializable description of the question, for the audit and the error text.</param>
    /// <param name="legacy">The compiler's own answer.</param>
    /// <param name="candidate">The second resolver's answer.</param>
    private void CompareResolution<T>(string kind, object location, T legacy, T candidate)
    {
        bool agreement =
            JsonSerializer.Serialize(legacy, BindingJson) == JsonSerializer.Serialize(candidate, BindingJson);
        bindingAudit.Add(
            new
            {
                kind,
                location,
                agreement,
                legacy,
                dotnet = candidate,
            }
        );
        if (!agreement)
            throw new CompilationException(
                $"HA_RESOLVER_MISMATCH {kind}: {JsonSerializer.Serialize(location, BindingJson)} legacy={JsonSerializer.Serialize(legacy, BindingJson)}; dotnet={JsonSerializer.Serialize(candidate, BindingJson)}"
            );
    }

    /// <summary>
    /// Finds the method that runs when the virtual or interface method <paramref name="target"/> is called on an
    /// object of the concrete type <paramref name="receiver"/>, and discovers it. Used to build the dispatch
    /// tables and to bind constrained calls.
    /// </summary>
    /// <param name="receiver">Concrete receiver type; for a boxed value, the value type.</param>
    /// <param name="target">The declared method instance.</param>
    private MethodModel ResolveImplementation(CliType receiver, MethodModel target)
    {
        var request = new DispatchBindingRequest(ExportBindingType(receiver), Binding(target.Handle, target.Generic));
        // Legacy answer (Legacy and Shadow modes): search the override, then express it as a binding whose type
        // arguments are those of the implementing class as instantiated in the receiver's hierarchy.
        MethodBinding? legacy = null;
        if (resolverMode != MethodResolverMode.DotNet)
        {
            legacyDispatchBindings++;
            var handle = ResolveOverride(receiver, LegacyDispatchTarget(receiver, target));
            legacy = Binding(handle, new(OwnerContext(receiver, handle).Types, target.Generic.Methods));
        }
        // Without a resolver the mode is Legacy, so the legacy answer exists.
        if (bindingResolver == null)
            return DiscoverBinding(legacy!);
        var candidate = ResolverCall("dispatch " + target.Name, () =>
            NormalizeBinding(
                bindingResolver.ResolveDispatch(request)
                    ?? throw new CompilationException("Missing dispatch implementation")
            )
        );
        // Check that the resolver's implementation can stand in for the target at a call site: decode its
        // signature in its own instantiation and compare it with the target's.
        var candidateDefinition = metadata.GetMethodDefinition(
            (MethodDefinitionHandle)MetadataTokens.EntityHandle(candidate.DefinitionToken)
        );
        var candidateSignature = candidateDefinition.DecodeSignature(
            signatures,
            new GenericContext(
                candidate.TypeArguments.Select(argument => ImportBindingType(argument)).ToArray(),
                candidate.MethodArguments.Select(argument => ImportBindingType(argument)).ToArray()
            )
        );
        // Two types are interchangeable when they are equal, or when both are references and a value of the
        // second is assignable to the first. Each implementation parameter must accept the target's parameter,
        // and the target's return type must accept the implementation's result.
        bool Compatible(CliType accepts, CliType provided) =>
            accepts == provided || accepts.IsReference && provided.IsReference && Accepts(accepts, provided);
        if (
            !candidateSignature.Header.IsInstance
            || candidateSignature.ParameterTypes.Length != target.Signature.ParameterTypes.Length
            || !candidateSignature.ParameterTypes.Zip(target.Signature.ParameterTypes, Compatible).All(ok => ok)
            || !Compatible(target.Signature.ReturnType, candidateSignature.ReturnType)
        )
            throw new CompilationException("Resolver dispatch signature mismatch: " + target.Name);
        // Shadow mode compares the two answers and keeps the legacy one; DotNet mode records and uses the
        // resolver's answer.
        if (resolverMode == MethodResolverMode.Shadow)
            CompareResolution("dispatch", request, legacy, candidate);
        else
            bindingAudit.Add(
                new
                {
                    kind = "dispatch",
                    request,
                    dotnet = candidate,
                }
            );
        return DiscoverBinding(resolverMode == MethodResolverMode.Shadow ? legacy! : candidate);
    }

    /// <summary>
    /// Asks the second resolver for the method that implements IDisposable.Dispose on <paramref name="type"/>
    /// and discovers it. System.IDisposable is a built-in type without a method definition in the assembly, so
    /// the request names it as an intrinsic instead of a declaration.
    /// </summary>
    /// <returns>The Dispose implementation, or null when no second resolver is configured.</returns>
    private MethodModel? ResolverDisposer(CliType type)
    {
        if (bindingResolver == null)
            return null;
        var request = new DispatchBindingRequest(ExportBindingType(type), null, "System.IDisposable.Dispose");
        var candidate = ResolverCall("dispose " + type, () =>
            NormalizeBinding(
                bindingResolver.ResolveDispatch(request)
                    ?? throw new CompilationException("Missing dispatch implementation")
            )
        );
        if (resolverMode == MethodResolverMode.DotNet)
            bindingAudit.Add(
                new
                {
                    kind = "dispose",
                    request,
                    dotnet = candidate,
                }
            );
        return DiscoverBinding(candidate);
    }

    /// <summary>
    /// Finds the override of Object.Equals(object) or Object.GetHashCode() that applies to
    /// <paramref name="type"/>, following the resolver mode like <see cref="ResolveImplementation"/>.
    /// </summary>
    /// <param name="type">A class or value type.</param>
    /// <param name="hash">True for GetHashCode, false for Equals.</param>
    /// <param name="legacyResolver">The legacy search, run only in Legacy and Shadow modes.</param>
    /// <returns>The override, or null when the type keeps the default behaviour.</returns>
    private MethodModel? ResolveEqualityOverride(CliType type, bool hash, Func<MethodModel?> legacyResolver)
    {
        MethodModel? legacy = null;
        if (resolverMode != MethodResolverMode.DotNet)
        {
            legacyDispatchBindings++;
            legacy = legacyResolver();
        }
        if (bindingResolver == null)
            return legacy;
        // Object's methods have no definition in the assembly, so they are requested as intrinsics.
        var request = new DispatchBindingRequest(
            ExportBindingType(type),
            null,
            hash ? "System.Object.GetHashCode" : "System.Object.Equals"
        );
        // Unlike other dispatch queries, a null answer is valid here: it means there is no override.
        var result = ResolverCall("object equality " + type, () => bindingResolver.ResolveDispatch(request));
        var candidate = result == null ? null : NormalizeBinding(result);
        if (resolverMode == MethodResolverMode.Shadow)
            CompareResolution(
                "objectEquality",
                request,
                legacy == null ? null : Binding(legacy.Handle, legacy.Generic),
                candidate
            );
        else
            bindingAudit.Add(
                new
                {
                    kind = "objectEquality",
                    request,
                    dotnet = candidate,
                }
            );
        return resolverMode == MethodResolverMode.Shadow ? legacy
            : candidate == null ? null
            : DiscoverBinding(candidate);
    }
}
