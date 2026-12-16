// Budgets that bound how much one compilation may discover. The command line (Program.cs) fills them from
// --max-methods, --max-generic-types and --max-assemblies; AotCompiler, Signatures and AssemblyLinker enforce
// them, so that a program which pulls in more code than expected stops with a diagnostic naming the option.
namespace NilFramework.Compiler;

/// <summary>Host compilation budgets. They do not reserve memory on the device.</summary>
/// <param name="MaxMethods">
/// Largest number of method instances reachable from the entry method; a generic method counts once per
/// instantiation. Checked in <c>AotCompiler.Discover</c>.
/// </param>
/// <param name="MaxGenericTypes">
/// Largest number of distinct constructed generic types. Checked in <c>Signatures.Construct</c>.
/// </param>
/// <param name="MaxAssemblies">
/// Largest number of input assemblies (the application plus its references) the linker accepts. Checked in
/// <c>AssemblyLinker.Link</c>.
/// </param>
public sealed record CompilationLimits(int MaxMethods = 256, int MaxGenericTypes = 128, int MaxAssemblies = 32)
{
    /// <summary>
    /// Rejects a budget that is below one or above the fixed ceiling of its kind. The messages name the
    /// command-line option without its leading dashes.
    /// </summary>
    public void Validate()
    {
        if (MaxMethods is < 1 or > 4096)
            throw new CompilationException("max-methods must be between 1 and 4096");
        if (MaxGenericTypes is < 1 or > 2048)
            throw new CompilationException("max-generic-types must be between 1 and 2048");
        if (MaxAssemblies is < 1 or > 256)
            throw new CompilationException("max-assemblies must be between 1 and 256");
    }
}
