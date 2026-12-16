using NilFramework.Compiler;

namespace NilFramework.DotNetResolver.Plugin;

// Compatibility/test override. Ordinary compilation uses the built-in provider.
public sealed class ExternalProvider : IMethodBindingResolverProvider
{
    public int ContractVersion => 2;

    public IMethodBindingResolver Create(string assembly, int maximumModules, int maximumBindings) =>
        new NilFramework.DotNetResolver.Provider().Create(assembly, maximumModules, maximumBindings);
}
