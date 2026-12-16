using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text.Json;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;
using NilFramework.Compiler;
using NilFramework.Experiments.DotNetTypeSystem;

namespace NilFramework.DotNetResolver;

public sealed class Provider : IMethodBindingResolverProvider
{
    public int ContractVersion => 2;

    public IMethodBindingResolver Create(string normalizedAssembly, int maximumModules, int maximumBindings) =>
        new Resolver(normalizedAssembly, maximumModules, maximumBindings);
}

internal sealed class Resolver : IMethodBindingResolver
{
    private static readonly JsonSerializerOptions BindingJson = new() { MaxDepth = 16384 };
    private readonly ResolverContext context;
    private readonly EcmaModule module;
    private readonly int maximumBindings;
    private readonly Dictionary<string, MethodBinding> cache = [];
    public string Name => "dotnet/runtime v10.0.0 ILCompiler.TypeSystem / contract 2";

    public Resolver(string assembly, int maximumModules, int maximumBindings)
    {
        this.maximumBindings = maximumBindings;
        context = new ResolverContext([assembly], maximumModules);
        try
        {
            module = context.Load(assembly);
        }
        catch
        {
            context.Dispose();
            throw;
        }
    }

    private TypeDesc Import(BindingType type, int depth = 0)
    {
        if (depth > 4096)
            throw new InvalidOperationException("Resolver type nesting limit exceeded");
        if (type.Kind == "Array")
            return context.GetArrayType(Import(type.Element!, depth + 1));
        if (type.Kind == "ByRef")
            return context.GetByRefType(Import(type.Element!, depth + 1));
        if (type.Kind == "Local")
        {
            var handle = MetadataTokens.EntityHandle(type.DefinitionToken);
            if (handle.Kind != HandleKind.TypeDefinition)
                throw new InvalidOperationException("Expected local TypeDef");
            var definition = (MetadataType)module.GetType(handle);
            var arguments = (type.Arguments ?? []).Select(t => Import(t, depth + 1)).ToArray();
            return arguments.Length == 0
                ? definition
                : context.GetInstantiatedType(definition, new Instantiation(arguments));
        }
        if (type.Kind != "System" || type.SystemName == null)
            throw new InvalidOperationException("Unknown binding type");
        int split = type.SystemName.LastIndexOf('.');
        string ns = type.SystemName[..split],
            name = type.SystemName[(split + 1)..];
        // Source profiles can define e.g. GPIO delegates locally; system types
        // resolve against the host corelib only for metadata binding.
        return module.GetType(ns, name, throwIfNotFound: false)
            ?? context.SystemModule.GetType(ns, name, throwIfNotFound: true);
    }

    private BindingType Export(TypeDesc type, int depth = 0)
    {
        if (depth > 4096)
            throw new InvalidOperationException("Resolver type nesting limit exceeded");
        if (type is ArrayType array)
        {
            if (!array.IsSzArray)
                throw new InvalidOperationException("Rectangular arrays are outside the target binding profile");
            return new("Array", Element: Export(array.ElementType, depth + 1));
        }
        if (type is ByRefType byref)
            return new("ByRef", Element: Export(byref.ParameterType, depth + 1));
        if (type.GetTypeDefinition() is not EcmaType definition)
            throw new InvalidOperationException("Unbound or non-metadata type in resolver result: " + type);
        var arguments = Enumerable
            .Range(0, type.Instantiation.Length)
            .Select(i => Export(type.Instantiation[i], depth + 1))
            .ToArray();
        if (ReferenceEquals(definition.EcmaModule, module))
            return new(
                "Local",
                MetadataTokens.GetToken(definition.Handle),
                Arguments: arguments.Length == 0 ? null : arguments
            );
        if (arguments.Length != 0)
            throw new InvalidOperationException("External generic type is outside the target profile: " + type);
        return new("System", SystemName: definition.Namespace + "." + definition.Name);
    }

    public MethodBinding Resolve(MethodBindingRequest request)
    {
        string key = JsonSerializer.Serialize(request, BindingJson);
        if (cache.TryGetValue(key, out var known))
            return known;
        Budget();
        var types = new Instantiation(request.TypeArguments.Select(t => Import(t)).ToArray());
        var methods = new Instantiation(request.MethodArguments.Select(t => Import(t)).ToArray());
        var token = MetadataTokens.EntityHandle(request.MethodToken);
        EntityHandle declaration =
            token.Kind == HandleKind.MethodSpecification
                ? module.MetadataReader.GetMethodSpecification((MethodSpecificationHandle)token).Method
                : token;
        var resolved = module.GetMethod(token);
        if (declaration.Kind == HandleKind.MethodDefinition)
        {
            var typical = (EcmaMethod)resolved.GetTypicalMethodDefinition();
            MethodDesc ownerMethod = typical;
            if (
                MetadataTokens.GetToken(((EcmaType)typical.OwningType).Handle) == request.CallerTypeToken
                && types.Length != 0
            )
                ownerMethod = context.GetMethodForInstantiatedType(
                    typical,
                    context.GetInstantiatedType((MetadataType)typical.OwningType, types)
                );
            if (token.Kind == HandleKind.MethodSpecification)
            {
                var arguments = Enumerable
                    .Range(0, resolved.Instantiation.Length)
                    .Select(i => resolved.Instantiation[i].InstantiateSignature(types, methods))
                    .ToArray();
                resolved = context.GetInstantiatedMethod(ownerMethod, new Instantiation(arguments));
            }
            else
                resolved = ownerMethod;
        }
        else
            resolved = resolved.InstantiateSignature(types, methods);
        if (!resolved.CheckConstraints())
            throw new InvalidOperationException("Generic constraints are not satisfied");
        var definition = (EcmaMethod)resolved.GetTypicalMethodDefinition();
        if (!ReferenceEquals(definition.Module, module))
            throw new InvalidOperationException("External method has no local target implementation: " + resolved);
        var result = new MethodBinding(
            MetadataTokens.GetToken(definition.Handle),
            Enumerable
                .Range(0, resolved.OwningType.Instantiation.Length)
                .Select(i => Export(resolved.OwningType.Instantiation[i]))
                .ToArray(),
            Enumerable.Range(0, resolved.Instantiation.Length).Select(i => Export(resolved.Instantiation[i])).ToArray()
        );
        cache.Add(key, result);
        return result;
    }

    private MethodBinding ExportMethod(MethodDesc resolved)
    {
        if (!resolved.CheckConstraints())
            throw new InvalidOperationException("Generic constraints are not satisfied");
        if (
            resolved.GetTypicalMethodDefinition() is not EcmaMethod definition
            || !ReferenceEquals(definition.Module, module)
        )
            throw new InvalidOperationException("External method has no local target implementation: " + resolved);
        return new(
            MetadataTokens.GetToken(definition.Handle),
            Enumerable
                .Range(0, resolved.OwningType.Instantiation.Length)
                .Select(i => Export(resolved.OwningType.Instantiation[i]))
                .ToArray(),
            Enumerable.Range(0, resolved.Instantiation.Length).Select(i => Export(resolved.Instantiation[i])).ToArray()
        );
    }

    private MethodDesc ImportMethod(MethodBinding binding)
    {
        var definition = module.GetMethod(MetadataTokens.EntityHandle(binding.DefinitionToken));
        MethodDesc result = definition;
        if (binding.TypeArguments.Length != 0)
            result = context.GetMethodForInstantiatedType(
                definition,
                context.GetInstantiatedType(
                    (MetadataType)definition.OwningType,
                    new Instantiation(binding.TypeArguments.Select(t => Import(t)).ToArray())
                )
            );
        if (binding.MethodArguments.Length != 0)
            result = context.GetInstantiatedMethod(
                result,
                new Instantiation(binding.MethodArguments.Select(t => Import(t)).ToArray())
            );
        return result;
    }

    private readonly Dictionary<string, FieldBinding> fields = [];
    private readonly Dictionary<string, MethodBinding?> dispatch = [];

    private void Budget()
    {
        if (fields.Count + dispatch.Count + cache.Count >= maximumBindings)
            throw new InvalidOperationException("Host resolver binding budget exceeded");
    }

    public FieldBinding ResolveField(MethodBindingRequest request)
    {
        string key = JsonSerializer.Serialize(request, BindingJson);
        if (fields.TryGetValue(key, out var known))
            return known;
        Budget();
        var types = new Instantiation(request.TypeArguments.Select(t => Import(t)).ToArray());
        var methods = new Instantiation(request.MethodArguments.Select(t => Import(t)).ToArray());
        var token = MetadataTokens.EntityHandle(request.MethodToken);
        var field = module.GetField(token);
        if (
            token.Kind == HandleKind.FieldDefinition
            && MetadataTokens.GetToken(((EcmaType)field.OwningType).Handle) == request.CallerTypeToken
            && types.Length != 0
        )
            field = context.GetFieldForInstantiatedType(
                field,
                context.GetInstantiatedType((MetadataType)field.OwningType, types)
            );
        else
            field = field.InstantiateSignature(types, methods);
        if (
            field.GetTypicalFieldDefinition() is not EcmaField definition
            || !ReferenceEquals(definition.Module, module)
        )
            throw new InvalidOperationException("External field has no local target implementation");
        var result = new FieldBinding(
            MetadataTokens.GetToken(definition.Handle),
            Export(field.OwningType),
            Export(field.FieldType)
        );
        fields.Add(key, result);
        return result;
    }

    public MethodBinding? ResolveDispatch(DispatchBindingRequest request)
    {
        string key = JsonSerializer.Serialize(request, BindingJson);
        if (dispatch.TryGetValue(key, out var known))
            return known;
        Budget();
        var result = Dispatch(request);
        dispatch.Add(key, result);
        return result;
    }

    private MethodBinding? Dispatch(DispatchBindingRequest request)
    {
        var receiver = Import(request.Receiver);
        bool equality =
            request.Intrinsic is "System.Object.Equals" or "System.Object.GetHashCode" or "System.Object.ToString";
        if (equality && request.Receiver.Kind != "Local")
            return null; // Target builtins keep their runtime semantics.
        MethodDesc declaration =
            equality
                ? context
                    .SystemModule.GetType("System", "Object", true)
                    .GetMethods()
                    .Single(m => m.Name == request.Intrinsic![14..] && !m.Signature.IsStatic)
            : request.Intrinsic == "System.IDisposable.Dispose"
                ? context
                    .SystemModule.GetType("System", "IDisposable", true)
                    .GetMethods()
                    .Single(m => m.Name == "Dispose")
            : request.Declaration != null ? ImportMethod(request.Declaration)
            : throw new InvalidOperationException("Missing dispatch declaration");
        var methodArguments = declaration.Instantiation;
        declaration = declaration.GetMethodDefinition();
        var algorithm = context.GetVirtualMethodAlgorithmForType(receiver);
        MethodDesc? implementation = declaration.OwningType.IsInterface ? null : declaration;
        // Upstream resolves an interface mapping at one hierarchy level. Its
        // documented contract requires the caller to walk inherited mappings.
        // A method the type implements by naming it wins: a collection also implements the IEnumerable of the
        // reference library, which this type system knows by the same name as the one of the framework sources.
        if (
            declaration.OwningType.IsInterface
            && declaration.GetTypicalMethodDefinition() is EcmaMethod named
            && ReferenceEquals(named.Module, module)
        )
            for (var current = receiver; current != null && implementation == null; current = current.BaseType)
            {
                if (current.GetTypeDefinition() is not EcmaType owner || !ReferenceEquals(owner.EcmaModule, module))
                    continue;
                var reader = module.MetadataReader;
                foreach (var handle in reader.GetTypeDefinition(owner.Handle).GetMethodImplementations())
                {
                    var record = reader.GetMethodImplementation(handle);
                    if (
                        record.MethodDeclaration != (EntityHandle)named.Handle
                        || record.MethodBody.Kind != HandleKind.MethodDefinition
                    )
                        continue;
                    var body = (MethodDesc)module.GetMethod(record.MethodBody);
                    implementation = current is InstantiatedType instantiated
                        ? context.GetMethodForInstantiatedType(body, instantiated)
                        : body;
                    break;
                }
            }
        if (declaration.OwningType.IsInterface)
            for (var current = receiver; current != null && implementation == null; current = current.BaseType)
            {
                implementation = algorithm.ResolveInterfaceMethodToVirtualMethodOnType(declaration, current)
                    ?? algorithm.ResolveVariantInterfaceMethodToVirtualMethodOnType(declaration, current);
            }
        if (implementation == null)
            throw new InvalidOperationException("Missing interface implementation: " + declaration + " on " + receiver);
        if (implementation.IsVirtual)
            implementation = algorithm.FindVirtualFunctionTargetMethodOnObjectType(implementation, receiver);
        if (implementation == null || implementation.IsAbstract)
            throw new InvalidOperationException("Missing concrete dispatch target");
        if (methodArguments.Length != 0)
            implementation = context.GetInstantiatedMethod(implementation, methodArguments);
        if (
            equality
            && implementation.GetTypicalMethodDefinition() is EcmaMethod external
            && !ReferenceEquals(external.Module, module)
        )
            return null;
        return ExportMethod(implementation);
    }

    public void Dispose() => context.Dispose();
}
