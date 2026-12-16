// The contract between the compiler and a method binding resolver.
//
// A binding resolver answers three questions from the metadata of the compiled assembly: which method definition
// and generic instantiation a method token denotes, which field a field token denotes, and which method
// implements a virtual or interface method for a given receiver type. The compiler has its own ("legacy") code
// for these questions (Generics.cs, TypeSystem.cs) and can ask a resolver built on the .NET type system in
// addition or instead; ResolverBridge.cs does the asking and the comparison.
//
// The types here are the public surface a resolver implements. They describe types and methods with metadata
// tokens and names only, so a resolver does not depend on the compiler's internal model (CliType, MethodModel).
// MethodResolverPlugin creates the built-in resolver (project NilFramework.DotNetResolver) or loads one from a
// plugin assembly.
using System.Reflection;
using System.Runtime.Loader;

namespace NilFramework.Compiler;

// Host-only boundary: binding cannot supply layout, GC descriptors or target code.
/// <summary>
/// A type as exchanged with a resolver. <paramref name="Kind"/> selects which of the other members are used.
/// </summary>
/// <param name="Kind">
/// "Local": a type defined in the compiled assembly (DefinitionToken, Arguments). "System": a built-in type
/// (SystemName). "Array": a single-dimensional array of Element. "ByRef": a managed pointer to Element.
/// </param>
/// <param name="DefinitionToken">Metadata token of the TypeDef row, for kind "Local".</param>
/// <param name="SystemName">Namespace-qualified name such as "System.Int32", for kind "System".</param>
/// <param name="Element">Element type, for kinds "Array" and "ByRef".</param>
/// <param name="Arguments">Generic type arguments of a "Local" type; null when it is not generic.</param>
public sealed record BindingType(
    string Kind,
    int DefinitionToken = 0,
    string? SystemName = null,
    BindingType? Element = null,
    BindingType[]? Arguments = null
);

/// <summary>
/// A request to resolve the token operand of an IL instruction, used for both method and field tokens.
/// </summary>
/// <param name="MethodToken">
/// The metadata token as it appears in the IL (MethodDef, MemberRef, MethodSpec or FieldDef).
/// </param>
/// <param name="CallerTypeToken">
/// TypeDef token of the type declaring the method that contains the instruction; 0 if unknown.
/// </param>
/// <param name="TypeArguments">Generic arguments of the containing method's declaring type.</param>
/// <param name="MethodArguments">Generic arguments of the containing method itself.</param>
public sealed record MethodBindingRequest(
    int MethodToken,
    int CallerTypeToken,
    BindingType[] TypeArguments,
    BindingType[] MethodArguments
);

/// <summary>
/// A resolved method instance: a method definition together with the generic arguments of its declaring type
/// and of the method.
/// </summary>
/// <param name="DefinitionToken">MethodDef token in the compiled assembly.</param>
public sealed record MethodBinding(int DefinitionToken, BindingType[] TypeArguments, BindingType[] MethodArguments);

/// <summary>A resolved field.</summary>
/// <param name="DefinitionToken">FieldDef token in the compiled assembly.</param>
/// <param name="Owner">The instantiated type that declares the field.</param>
/// <param name="FieldType">The field's type after substituting the owner's generic arguments.</param>
public sealed record FieldBinding(int DefinitionToken, BindingType Owner, BindingType FieldType);

/// <summary>
/// A request for the method that implements a virtual or interface method on a concrete receiver type.
/// </summary>
/// <param name="Receiver">The concrete type of the object (for a boxed value, the value type).</param>
/// <param name="Declaration">The declared method being called; null when <paramref name="Intrinsic"/> is given.</param>
/// <param name="Intrinsic">
/// Names a method of a built-in type that has no definition in the assembly and so cannot be given as a
/// <see cref="MethodBinding"/>: "System.Object.Equals", "System.Object.GetHashCode", "System.Object.ToString"
/// or "System.IDisposable.Dispose".
/// </param>
public sealed record DispatchBindingRequest(BindingType Receiver, MethodBinding? Declaration, string? Intrinsic = null);

/// <summary>
/// A resolver bound to one assembly. Implementations report a request they cannot satisfy by throwing; the
/// compiler turns any exception into a compilation error.
/// </summary>
public interface IMethodBindingResolver : IDisposable
{
    /// <summary>Human-readable identification of the resolver implementation.</summary>
    string Name { get; }

    /// <summary>Resolves a method token to the method instance it denotes.</summary>
    MethodBinding Resolve(MethodBindingRequest request);

    /// <summary>
    /// Resolves a field token; the token is passed in <see cref="MethodBindingRequest.MethodToken"/>.
    /// </summary>
    FieldBinding ResolveField(MethodBindingRequest request);

    /// <summary>
    /// Finds the implementation of a virtual or interface method for a receiver type. Null means the receiver
    /// has no implementation of its own; the compiler accepts null only for the System.Object intrinsics.
    /// </summary>
    MethodBinding? ResolveDispatch(DispatchBindingRequest request);
}

/// <summary>Factory that a resolver assembly exposes; the entry point of a resolver plugin.</summary>
public interface IMethodBindingResolverProvider
{
    /// <summary>Version of this contract the provider was built against. The compiler requires 2.</summary>
    int ContractVersion { get; }

    /// <summary>Creates a resolver for one assembly.</summary>
    /// <param name="normalizedAssembly">Path of the assembly being compiled.</param>
    /// <param name="maximumModules">Upper bound on the number of modules the resolver may load.</param>
    /// <param name="maximumBindings">Upper bound on the number of bindings the resolver may compute.</param>
    IMethodBindingResolver Create(string normalizedAssembly, int maximumModules, int maximumBindings);
}

/// <summary>Selects which resolver decides and whether the two are compared.</summary>
public enum MethodResolverMode
{
    /// <summary>Only the compiler's own resolver runs; no second resolver is created.</summary>
    Legacy,

    /// <summary>Both run, the legacy answer is used, and any disagreement fails with HA_RESOLVER_MISMATCH.</summary>
    Shadow,

    /// <summary>The .NET type system resolver decides. This is the default.</summary>
    DotNet,
}

/// <summary>Creates binding resolvers: the built-in one, or one loaded from a plugin assembly.</summary>
public static class MethodResolverPlugin
{
    /// <summary>
    /// Creates the built-in resolver (NilFramework.DotNetResolver) for <paramref name="assembly"/>.
    /// </summary>
    /// <exception cref="CompilationException">The type system library is not next to the compiler.</exception>
    public static IMethodBindingResolver CreateDefault(string assembly, CompilationLimits limits)
    {
        // ProjectReference consumers can copy a raw dependency without adding
        // it to their own deps.json. Resolve only our colocated host library.
        string dependency = Path.Combine(
            Path.GetDirectoryName(typeof(AotCompiler).Assembly.Location)!,
            "NilFramework.Upstream.TypeSystem.dll"
        );
        if (!File.Exists(dependency))
            throw new CompilationException("Default .NET resolver dependency is missing: " + dependency);
        // Load the library into the default context before any code that refers to its types is compiled by
        // the JIT. CreateBuiltin is the only method that touches the resolver's types.
        AssemblyLoadContext.Default.LoadFromAssemblyPath(dependency);
        return CreateBuiltin(assembly, limits);
    }

    /// <summary>
    /// Instantiates the built-in provider. Kept out of line (NoInlining) so that the runtime binds the resolver
    /// assembly and its dependency only when this method is first called, after <see cref="CreateDefault"/> has
    /// loaded the dependency. The limits passed are the assembly budget plus 8 and 64 bindings per method of
    /// the method budget.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static IMethodBindingResolver CreateBuiltin(string assembly, CompilationLimits limits) =>
        new NilFramework.DotNetResolver.Provider().Create(assembly, limits.MaxAssemblies + 8, limits.MaxMethods * 64);

    /// <summary>
    /// Isolated, unloadable load context for a resolver plugin and its private dependencies.
    /// </summary>
    /// <param name="path">Full path of the plugin assembly.</param>
    private sealed class LoadContext(string path) : AssemblyLoadContext(isCollectible: true)
    {
        /// <summary>Resolves the plugin's dependencies from the .deps.json file next to it.</summary>
        private readonly AssemblyDependencyResolver dependencies = new(path);

        /// <summary>Called by the runtime for every assembly the plugin refers to.</summary>
        protected override Assembly? Load(AssemblyName name)
        {
            // The contract assembly (this compiler) must be the instance already loaded in the host. A second
            // copy would define a different IMethodBindingResolverProvider type and the plugin's provider
            // could not be cast to the host's interface.
            var contract = typeof(IMethodBindingResolverProvider).Assembly;
            if (name.Name == contract.GetName().Name)
            {
                if (!AssemblyName.ReferenceMatchesDefinition(name, contract.GetName()))
                    throw new CompilationException("Resolver contract assembly mismatch");
                return contract;
            }
            // Other dependencies: as listed in the plugin's deps.json, else a DLL of that name in the plugin's
            // directory. Returning null lets the default context supply framework assemblies.
            string? candidate = dependencies.ResolveAssemblyToPath(name);
            candidate ??= Path.Combine(Path.GetDirectoryName(path)!, name.Name + ".dll");
            return File.Exists(candidate) ? LoadFromAssemblyPath(candidate) : null;
        }
    }

    /// <summary>
    /// Wraps a plugin's resolver and forwards every call to it; disposing it also unloads the plugin's load
    /// context.
    /// </summary>
    private sealed class Lifetime(IMethodBindingResolver resolver, LoadContext context) : IMethodBindingResolver
    {
        /// <inheritdoc/>
        public string Name => resolver.Name;

        /// <inheritdoc/>
        public MethodBinding Resolve(MethodBindingRequest request) => resolver.Resolve(request);

        /// <inheritdoc/>
        public FieldBinding ResolveField(MethodBindingRequest request) => resolver.ResolveField(request);

        /// <inheritdoc/>
        public MethodBinding? ResolveDispatch(DispatchBindingRequest request) => resolver.ResolveDispatch(request);

        /// <summary>Disposes the resolver, then unloads the plugin even if disposal throws.</summary>
        public void Dispose()
        {
            try
            {
                resolver.Dispose();
            }
            finally
            {
                context.Unload();
            }
        }
    }

    /// <summary>
    /// Loads a resolver from a plugin assembly, which must contain exactly one concrete
    /// <see cref="IMethodBindingResolverProvider"/> with contract version 2.
    /// </summary>
    /// <param name="pluginPath">Path of the plugin DLL.</param>
    /// <param name="normalizedAssembly">Path of the assembly being compiled, passed on to the provider.</param>
    /// <param name="limits">Compilation budgets from which the resolver's own limits are derived.</param>
    /// <exception cref="CompilationException">The plugin is missing, invalid or fails to initialize.</exception>
    public static IMethodBindingResolver Open(string pluginPath, string normalizedAssembly, CompilationLimits limits)
    {
        string path = Path.GetFullPath(pluginPath);
        if (!File.Exists(path))
            throw new CompilationException("Resolver plugin does not exist: " + path);
        var context = new LoadContext(path);
        try
        {
            var assembly = context.LoadFromAssemblyPath(path);
            // Find the provider by interface, since its type name is not part of the contract.
            var providers = assembly
                .GetTypes()
                .Where(type => !type.IsAbstract && typeof(IMethodBindingResolverProvider).IsAssignableFrom(type))
                .ToArray();
            if (providers.Length != 1)
                throw new CompilationException("Resolver plugin must expose exactly one provider");
            var provider = (IMethodBindingResolverProvider)Activator.CreateInstance(providers[0])!;
            if (provider.ContractVersion != 2)
                throw new CompilationException("Unsupported resolver contract version (expected 2)");
            // The same limits as for the built-in resolver (see CreateBuiltin).
            return new Lifetime(
                provider.Create(normalizedAssembly, limits.MaxAssemblies + 8, limits.MaxMethods * 64)
                    ?? throw new CompilationException("Resolver provider returned null"),
                context
            );
        }
        catch (Exception exception)
        {
            // Any failure, including the checks above, releases the plugin and is reported as one error.
            context.Unload();
            throw new CompilationException("Cannot load host resolver: " + exception.Message);
        }
    }
}
