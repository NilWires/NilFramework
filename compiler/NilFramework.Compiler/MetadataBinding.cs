using System.Reflection;
using System.Runtime.Loader;

namespace NilFramework.Compiler;

// Host-only boundary: binding cannot supply layout, GC descriptors or target code.
public sealed record BindingType(string Kind, int DefinitionToken = 0, string? SystemName = null,
    BindingType? Element = null, BindingType[]? Arguments = null);
public sealed record MethodBindingRequest(int MethodToken, int CallerTypeToken, BindingType[] TypeArguments, BindingType[] MethodArguments);
public sealed record MethodBinding(int DefinitionToken, BindingType[] TypeArguments, BindingType[] MethodArguments);
public sealed record FieldBinding(int DefinitionToken, BindingType Owner, BindingType FieldType);
public sealed record DispatchBindingRequest(BindingType Receiver, MethodBinding? Declaration, string? Intrinsic = null);
public interface IMethodBindingResolver : IDisposable
{
    string Name { get; }
    MethodBinding Resolve(MethodBindingRequest request);
    FieldBinding ResolveField(MethodBindingRequest request);
    MethodBinding? ResolveDispatch(DispatchBindingRequest request);
}
public interface IMethodBindingResolverProvider
{
    int ContractVersion { get; }
    IMethodBindingResolver Create(string normalizedAssembly, int maximumModules, int maximumBindings);
}
public enum MethodResolverMode { Legacy, Shadow, DotNet }

public static class MethodResolverPlugin
{
    public static IMethodBindingResolver CreateDefault(string assembly, CompilationLimits limits)
    {
        // ProjectReference consumers can copy a raw dependency without adding
        // it to their own deps.json. Resolve only our colocated host library.
        string dependency = Path.Combine(Path.GetDirectoryName(typeof(AotCompiler).Assembly.Location)!, "NilFramework.Upstream.TypeSystem.dll");
        if (!File.Exists(dependency)) throw new CompilationException("Default .NET resolver dependency is missing: " + dependency);
        AssemblyLoadContext.Default.LoadFromAssemblyPath(dependency);
        return CreateBuiltin(assembly, limits);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static IMethodBindingResolver CreateBuiltin(string assembly, CompilationLimits limits)
        => new NilFramework.DotNetResolver.Provider().Create(assembly, limits.MaxAssemblies + 8, limits.MaxMethods * 64);

    private sealed class LoadContext(string path) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver dependencies = new(path);
        protected override Assembly? Load(AssemblyName name)
        {
            var contract = typeof(IMethodBindingResolverProvider).Assembly;
            if (name.Name == contract.GetName().Name) {
                if (!AssemblyName.ReferenceMatchesDefinition(name, contract.GetName())) throw new CompilationException("Resolver contract assembly mismatch");
                return contract;
            }
            string? candidate = dependencies.ResolveAssemblyToPath(name);
            candidate ??= Path.Combine(Path.GetDirectoryName(path)!, name.Name + ".dll");
            return File.Exists(candidate) ? LoadFromAssemblyPath(candidate) : null;
        }
    }
    private sealed class Lifetime(IMethodBindingResolver resolver, LoadContext context) : IMethodBindingResolver
    {
        public string Name => resolver.Name;
        public MethodBinding Resolve(MethodBindingRequest request) => resolver.Resolve(request);
        public FieldBinding ResolveField(MethodBindingRequest request) => resolver.ResolveField(request);
        public MethodBinding? ResolveDispatch(DispatchBindingRequest request) => resolver.ResolveDispatch(request);
        public void Dispose() { try { resolver.Dispose(); } finally { context.Unload(); } }
    }
    public static IMethodBindingResolver Open(string pluginPath, string normalizedAssembly, CompilationLimits limits)
    {
        string path = Path.GetFullPath(pluginPath);
        if (!File.Exists(path)) throw new CompilationException("Resolver plugin does not exist: " + path);
        var context = new LoadContext(path);
        try {
            var assembly = context.LoadFromAssemblyPath(path);
            var providers = assembly.GetTypes().Where(t => !t.IsAbstract && typeof(IMethodBindingResolverProvider).IsAssignableFrom(t)).ToArray();
            if (providers.Length != 1) throw new CompilationException("Resolver plugin must expose exactly one provider");
            var provider = (IMethodBindingResolverProvider)Activator.CreateInstance(providers[0])!;
            if (provider.ContractVersion != 2) throw new CompilationException("Unsupported resolver contract version (expected 2)");
            return new Lifetime(provider.Create(normalizedAssembly, limits.MaxAssemblies + 8, limits.MaxMethods * 64) ?? throw new CompilationException("Resolver provider returned null"), context);
        }
        catch (Exception exception) {
            context.Unload();
            throw new CompilationException("Cannot load host resolver: " + exception.Message);
        }
    }
}
