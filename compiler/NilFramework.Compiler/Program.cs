using NilFramework.Compiler;

// Diagnostics and generated files use invariant formatting on every host.
System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
System.Globalization.CultureInfo.DefaultThreadCurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
try
{
    var options=args.Skip(3).Where(o=>!o.StartsWith("--reference=") && !o.StartsWith("--link-dir=") && !o.StartsWith("--resolver-plugin=")).ToArray();
    var resolverPlugins = args.Skip(3).Where(o=>o.StartsWith("--resolver-plugin=")).Select(o=>o[18..]).ToArray();
    var references=args.Skip(3).Where(o=>o.StartsWith("--reference=")).Select(o=>o[12..]).ToArray();
    var linkDirs=args.Skip(3).Where(o=>o.StartsWith("--link-dir=")).Select(o=>o[11..]).ToArray();
    string[] budgetKeys = ["--max-methods=", "--max-generic-types=", "--max-assemblies="];
    bool Budget(string option) => budgetKeys.Any(option.StartsWith);
    if (args.Length<3 || linkDirs.Length>1 || resolverPlugins.Length>1 || resolverPlugins.Any(string.IsNullOrWhiteSpace) || references.Any(string.IsNullOrWhiteSpace) || linkDirs.Any(string.IsNullOrWhiteSpace) || options.Distinct().Count()!=options.Length || options.Any(o=>o is not ("--objects=arm32" or "--objects=host64" or "--optimize" or "--usb-debug" or "--park-infinite-sleep" or "--resolver=legacy" or "--resolver=shadow" or "--resolver=dotnet") && !Budget(o)) || options.Count(o=>o.StartsWith("--objects="))>1 || options.Count(o=>o.StartsWith("--resolver="))>1 || budgetKeys.Any(k => options.Count(o=>o.StartsWith(k)) > 1))
    {
        Console.Error.WriteLine("Usage: NilFramework.Compiler <assembly.dll> <Namespace.Type.Method> <output.ll> [--objects=arm32|--objects=host64] [--optimize|--usb-debug] [--park-infinite-sleep] [--reference=<library.dll> ...] [--link-dir=<generated directory>] [--max-methods=N] [--max-generic-types=N] [--max-assemblies=N] [--resolver=shadow|dotnet] [--resolver-plugin=<host-adapter.dll>]");
        return 2;
    }
    int Limit(string key, int fallback) {
        string? option = options.SingleOrDefault(o => o.StartsWith(key));
        if (option == null) return fallback;
        if (!int.TryParse(option[key.Length..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value))
            throw new CompilationException($"{key[..^1]} requires a positive integer");
        return value;
    }
    var limits = new CompilationLimits(Limit(budgetKeys[0],256), Limit(budgetKeys[1],128), Limit(budgetKeys[2],32));
    limits.Validate();
    if (options.Contains("--resolver=legacy")) throw new CompilationException("The legacy resolver is only available through shadow comparisons");
    var resolverMode = options.Contains("--resolver=shadow") ? MethodResolverMode.Shadow : MethodResolverMode.DotNet;
    bool objects = options.Any(o=>o.StartsWith("--objects="));
    if (objects) Console.Error.WriteLine("Experimental managed profile ABI 5: explicit HaContext* entry argument; native callers must inspect pending exceptions. See docs/abi5-managed-and-serial.md.");
    AssemblyLinker.Result? linked=null;
    if(references.Length!=0)linked=AssemblyLinker.Link(args[0],references,linkDirs.SingleOrDefault() ?? Path.ChangeExtension(Path.GetFullPath(args[2]),".managed"), limits.MaxAssemblies);
    else if(linkDirs.Length!=0)throw new CompilationException("--link-dir requires at least one --reference");
    string assembly = linked?.AssemblyPath ?? args[0];
    using var resolver = resolverPlugins.Length == 0 ? null : MethodResolverPlugin.Open(resolverPlugins[0], assembly, limits);
    using var compiler = new AotCompiler(assembly, objects, options.Contains("--objects=host64") ? 64 : 32,options.Contains("--optimize"),options.Contains("--usb-debug"), limits, resolver, resolverMode) { ParkInfiniteSleep = options.Contains("--park-infinite-sleep") };
    var result = compiler.Compile(args[1]);
    var debugMap = compiler.DebugMap();
    if(linked!=null) {
        var map=System.Text.Json.Nodes.JsonNode.Parse(debugMap)!;
        map["inputAssemblies"]=System.Text.Json.JsonSerializer.SerializeToNode(linked.Inputs);
        debugMap=map.ToJsonString(new System.Text.Json.JsonSerializerOptions{WriteIndented=true});
    }
    var interopHeader = compiler.InteropHeader();
    var output = Path.GetFullPath(args[2]);
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    // Compile fully before touching the output: rejected IL must never produce a partial module.
    File.WriteAllText(output, result);
    File.WriteAllText(Path.ChangeExtension(output,".nilframework.json"),debugMap);
    if(interopHeader!=null)File.WriteAllText(Path.ChangeExtension(output,".interop.h"),interopHeader);
    Console.WriteLine($"NilFramework: {args[1]} -> {output}");
    return 0;
}
catch (Exception ex) when (ex is CompilationException or BadImageFormatException or IOException)
{
    Console.Error.WriteLine($"HA0001: {ex.Message}");
    return 1;
}
