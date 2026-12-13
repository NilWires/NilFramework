namespace NilFramework.Compiler;

/// <summary>Host compilation budgets. They do not reserve memory on the device.</summary>
public sealed record CompilationLimits(int MaxMethods = 256, int MaxGenericTypes = 128, int MaxAssemblies = 32)
{
    public void Validate()
    {
        if (MaxMethods is < 1 or > 4096) throw new CompilationException("max-methods must be between 1 and 4096");
        if (MaxGenericTypes is < 1 or > 2048) throw new CompilationException("max-generic-types must be between 1 and 2048");
        if (MaxAssemblies is < 1 or > 256) throw new CompilationException("max-assemblies must be between 1 and 256");
    }
}
