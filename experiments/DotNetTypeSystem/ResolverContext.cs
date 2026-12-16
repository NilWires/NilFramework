using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace NilFramework.Experiments.DotNetTypeSystem;

// Metadata-only host experiment. No target layout/GC algorithm is selected.
// Upstream descriptors must never determine the NilFramework runtime ABI implicitly.
internal sealed class ResolverContext : MetadataTypeSystemContext, IDisposable
{
    private readonly Dictionary<string, string> paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EcmaModule> modules = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PEReader> readers = [];
    private readonly MetadataRuntimeInterfacesAlgorithm interfaces = new();
    private readonly MetadataVirtualMethodAlgorithm virtuals = new();
    private readonly int maximumModules;
    private readonly Dictionary<string, MetadataType> profileTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<ModuleDesc, ModuleDesc> facades = [];

    internal static string ProfileContractName(string ns, string name) =>
        ns == "NilFramework.CompilerServices" && name is "RuntimeType" or "RuntimeTypeHandle"
            ? "System." + (name == "RuntimeType" ? "Type" : "RuntimeTypeHandle")
            : ns + "." + name;

    internal static bool IsProfileContract(string ns, string name) =>
        ns == "System"
            && name
                is "Type"
                    or "RuntimeTypeHandle"
                    or "Nullable`1"
                    or "Nullable"
                    or "Action`1"
                    or "Action`2"
                    or "Action`3"
                    or "Action`4"
                    or "Func`1"
                    or "Func`2"
                    or "Func`3"
                    or "Func`4"
                    or "Func`5"
                    or "Comparison`1"
                    or "Predicate`1"
                    or "Converter`2"
                    or "EventHandler`1"
        || ns == "System"
            && name is "IEquatable`1" or "StringSplitOptions" or "TypeCode" or "EventHandler" or "EventArgs"
        || ns == "System.Threading" && name == "Monitor"
        || ns == "System.Reflection" && name is "MemberInfo" or "MethodBase" or "MethodInfo"
        || ns == "System.Collections"
            && name is "IEnumerable" or "IEnumerator" or "ICollection" or "IList" or "IComparer" or "IEqualityComparer"
        || ns == "System.Collections.Generic"
            && name
                is "IEnumerable`1"
                    or "IEnumerator`1"
                    or "ICollection`1"
                    or "IList`1"
                    or "IReadOnlyCollection`1"
                    or "IReadOnlyList`1"
                    or "IComparer`1"
                    or "IEqualityComparer`1";

    private sealed class ProfileModule(ModuleDesc source, Dictionary<string, MetadataType> types)
        : ModuleDesc(source.Context, source.Assembly)
    {
        public override object GetType(string ns, string name, NotFoundBehavior behavior) =>
            types.TryGetValue(ns + "." + name, out var type) ? type : source.GetType(ns, name, behavior);

        public override MetadataType GetGlobalModuleType() => source.GetGlobalModuleType();

        public override IEnumerable<MetadataType> GetAllTypes() => source.GetAllTypes();
    }

    public ResolverContext(IEnumerable<string> inputs, int maximumModules = 32)
        : base(new TargetDetails(TargetArchitecture.ARM, TargetOS.Unknown, TargetAbi.Unknown))
    {
        if (maximumModules < 1)
            throw new ArgumentOutOfRangeException(nameof(maximumModules));
        this.maximumModules = maximumModules;
        string runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        foreach (
            string path in ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator)
        )
            if (Path.GetDirectoryName(path) == runtimeDirectory)
            {
                string name = AssemblyName.GetAssemblyName(path).Name!;
                if (!paths.TryAdd(name, path) && paths[name] != path)
                    throw new InvalidOperationException("Ambiguous host platform assembly: " + name);
            }
        foreach (string input in inputs)
        {
            string path = Path.GetFullPath(input),
                name = AssemblyName.GetAssemblyName(path).Name!;
            if (!paths.TryAdd(name, path))
                throw new InvalidOperationException("Duplicate or platform-shadowing assembly: " + name);
        }
        try
        {
            // Bind only explicitly supplied profile contracts. Host metadata stays
            // host-only; neither its layout nor its runtime implementation is used.
            foreach (string input in inputs)
            {
                var module = Load(input);
                foreach (var type in module.GetAllTypes())
                    if (
                        (
                            IsProfileContract(type.Namespace, type.Name)
                            || type.Namespace == "NilFramework.CompilerServices"
                                && type.Name is "RuntimeType" or "RuntimeTypeHandle"
                        ) && !profileTypes.TryAdd(ProfileContractName(type.Namespace, type.Name), type)
                    )
                        throw new InvalidOperationException("Duplicate profile contract: " + type);
            }
            SetSystemModule(ResolveAssembly(AssemblyNameInfo.Parse(typeof(object).Assembly.FullName!), true));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int LoadedModules => modules.Count;
    public override bool SupportsCanon => false;
    public override bool SupportsUniversalCanon => false;

    public override ModuleDesc ResolveAssembly(AssemblyNameInfo name, bool throwIfNotFound = true)
    {
        if (!paths.TryGetValue(name.Name, out string? path))
        {
            if (!throwIfNotFound)
                return null!;
            throw new FileNotFoundException("Assembly not explicitly supplied: " + name.FullName);
        }
        if (
            !string.Equals(
                AssemblyName.GetAssemblyName(path).FullName,
                name.FullName,
                StringComparison.OrdinalIgnoreCase
            )
        )
            throw new InvalidOperationException("Assembly identity mismatch: " + name.FullName);
        if (modules.TryGetValue(name.Name, out var known))
            return Facade(known);
        if (modules.Count >= maximumModules)
            throw new InvalidOperationException("Host resolver module budget exceeded");
        var reader = new PEReader(File.OpenRead(path));
        try
        {
            var module = EcmaModule.Create(this, reader, containingAssembly: null);
            modules.Add(name.Name, module);
            readers.Add(reader);
            return Facade(module);
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    private ModuleDesc Facade(EcmaModule module)
    {
        if (
            profileTypes.Count == 0
            || Path.GetDirectoryName(paths[module.Assembly.GetName().Name])
                != Path.GetDirectoryName(typeof(object).Assembly.Location)
        )
            return module;
        if (!facades.TryGetValue(module, out var facade))
            facades.Add(module, facade = new ProfileModule(module, profileTypes));
        return facade;
    }

    public EcmaModule Load(string path)
    {
        var name = AssemblyNameInfo.Parse(AssemblyName.GetAssemblyName(path).FullName!);
        ResolveAssembly(name);
        return modules[name.Name];
    }

    protected override RuntimeInterfacesAlgorithm GetRuntimeInterfacesAlgorithmForDefType(DefType type) => interfaces;

    protected override RuntimeInterfacesAlgorithm GetRuntimeInterfacesAlgorithmForNonPointerArrayType(ArrayType type) =>
        new ArrayInterfaces(this);

    private sealed class ArrayInterfaces(ResolverContext context) : RuntimeInterfacesAlgorithm
    {
        public override DefType[] ComputeRuntimeInterfaces(TypeDesc type)
        {
            var result = new List<DefType>();
            void Add(DefType contract)
            {
                if (result.Contains(contract))
                    return;
                foreach (var parent in contract.RuntimeInterfaces)
                    Add(parent);
                result.Add(contract);
            }
            foreach (string name in new[] { "IEnumerable", "ICollection", "IList" })
                if (context.SystemModule.GetType("System.Collections", name, false) is { } contract)
                    Add(contract);
            if (type is ArrayType { IsSzArray: true } array)
                foreach (
                    string name in new[]
                    {
                        "IEnumerable`1",
                        "ICollection`1",
                        "IList`1",
                        "IReadOnlyCollection`1",
                        "IReadOnlyList`1",
                    }
                )
                    if (context.SystemModule.GetType("System.Collections.Generic", name, false) is { } definition)
                        Add(context.GetInstantiatedType(definition, new Instantiation([array.ElementType])));
            return result.ToArray();
        }
    }

    public override VirtualMethodAlgorithm GetVirtualMethodAlgorithmForType(TypeDesc type) => virtuals;

    public void Dispose()
    {
        foreach (var reader in readers)
            reader.Dispose();
        readers.Clear();
        modules.Clear();
    }
}
