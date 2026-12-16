// Command line of the compiler (top-level statements; this file is the process entry point).
//
//   NilFramework.Compiler <assembly.dll> <Namespace.Type.Method> <output.ll> [options]
//
// It parses the options, merges the referenced libraries into the application with AssemblyLinker when
// --reference is given, runs AotCompiler on the resulting assembly and writes three files next to each other:
// the LLVM IR module (<output>.ll), the debug map (<output>.nilframework.json) and, when the program uses
// marshalled interop, a C header (<output>.interop.h). clang and the firmware build take over from there.
//
// Exit codes: 0 success, 1 the input was refused (diagnostic HA0001 on stderr), 2 invalid command line.
using NilFramework.Compiler;

// Diagnostics and generated files use invariant formatting on every host.
System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
try
{
    // args[0] is the input assembly, args[1] the entry method, args[2] the output path; options start at
    // args[3]. The three options that carry a path are split off first; `options` keeps the rest, which are
    // either fixed words or budgets and can therefore be checked against a closed list.
    var options = args.Skip(3)
        .Where(option =>
            !option.StartsWith("--reference=")
            && !option.StartsWith("--link-dir=")
            && !option.StartsWith("--resolver-plugin=")
        )
        .ToArray();
    // The slice start in each line is the length of the option prefix, so what remains is the path.
    var resolverPlugins = args.Skip(3)
        .Where(option => option.StartsWith("--resolver-plugin="))
        .Select(option => option[18..])
        .ToArray();
    var references = args.Skip(3)
        .Where(option => option.StartsWith("--reference="))
        .Select(option => option[12..])
        .ToArray();
    var linkDirs = args.Skip(3)
        .Where(option => option.StartsWith("--link-dir="))
        .Select(option => option[11..])
        .ToArray();
    // Prefixes of the options that set a CompilationLimits budget, in the order of its constructor parameters.
    string[] budgetKeys = ["--max-methods=", "--max-generic-types=", "--max-assemblies="];
    // True when the option sets one of the budgets.
    bool Budget(string option) => budgetKeys.Any(option.StartsWith);
    // Reject the command line as a whole: too few positional arguments, a repeated single-use option, an empty
    // path, the same option twice, an unknown option, or two options of one family (--objects=, --resolver=,
    // one budget). --reference may repeat. Values of budgets are checked later, by Limit.
    if (
        args.Length < 3
        || linkDirs.Length > 1
        || resolverPlugins.Length > 1
        || resolverPlugins.Any(string.IsNullOrWhiteSpace)
        || references.Any(string.IsNullOrWhiteSpace)
        || linkDirs.Any(string.IsNullOrWhiteSpace)
        || options.Distinct().Count() != options.Length
        || options.Any(option =>
            option
                is not (
                    "--objects=arm32"
                    or "--objects=host64"
                    or "--optimize"
                    or "--usb-debug"
                    or "--park-infinite-sleep"
                    or "--resolver=legacy"
                    or "--resolver=shadow"
                    or "--resolver=dotnet"
                )
            && !Budget(option)
        )
        || options.Count(option => option.StartsWith("--objects=")) > 1
        || options.Count(option => option.StartsWith("--resolver=")) > 1
        || budgetKeys.Any(key => options.Count(option => option.StartsWith(key)) > 1)
    )
    {
        Console.Error.WriteLine(
            "Usage: NilFramework.Compiler <assembly.dll> <Namespace.Type.Method> <output.ll> [--objects=arm32|--objects=host64] [--optimize|--usb-debug] [--park-infinite-sleep] [--reference=<library.dll> ...] [--link-dir=<generated directory>] [--max-methods=N] [--max-generic-types=N] [--max-assemblies=N] [--resolver=shadow|dotnet] [--resolver-plugin=<host-adapter.dll>]"
        );
        return 2;
    }
    // Reads the budget whose option starts with `key`, or returns `fallback` when the option is absent.
    int Limit(string key, int fallback)
    {
        string? option = options.SingleOrDefault(candidate => candidate.StartsWith(key));
        if (option == null)
            return fallback;
        // NumberStyles.None admits decimal digits only: no sign, no spaces, no separators. key[..^1] drops
        // the trailing '=' so that the message shows the option name.
        if (
            !int.TryParse(
                option[key.Length..],
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out int value
            )
        )
            throw new CompilationException($"{key[..^1]} requires a positive integer");
        return value;
    }
    // The fallbacks repeat the defaults of CompilationLimits. Validate also refuses zero and values above the
    // ceilings.
    var limits = new CompilationLimits(Limit(budgetKeys[0], 256), Limit(budgetKeys[1], 128), Limit(budgetKeys[2], 32));
    limits.Validate();
    // --resolver=legacy passes the option check above only to get this specific message. The .NET resolver is
    // the default; shadow mode runs both resolvers and fails the compilation where they disagree.
    if (options.Contains("--resolver=legacy"))
        throw new CompilationException("The legacy resolver is only available through shadow comparisons");
    var resolverMode = options.Contains("--resolver=shadow") ? MethodResolverMode.Shadow : MethodResolverMode.DotNet;
    // Either --objects= value turns on the managed object profile (heap objects, strings, arrays, exceptions).
    // The value picks the pointer width further down: host64 is 64 bits, arm32 is 32 bits.
    bool objects = options.Any(option => option.StartsWith("--objects="));
    if (objects)
        Console.Error.WriteLine(
            "Experimental managed profile ABI 5: explicit HaContext* entry argument; native callers must inspect pending exceptions. See docs/abi5-managed-and-serial.md."
        );
    // With references, compile the merged assembly instead of the application. The merged files go to
    // --link-dir, or by default to a directory named after the output file with the extension .managed.
    AssemblyLinker.Result? linked = null;
    if (references.Length != 0)
        linked = AssemblyLinker.Link(
            args[0],
            references,
            linkDirs.SingleOrDefault() ?? Path.ChangeExtension(Path.GetFullPath(args[2]), ".managed"),
            limits.MaxAssemblies
        );
    else if (linkDirs.Length != 0)
        throw new CompilationException("--link-dir requires at least one --reference");
    string assembly = linked?.AssemblyPath ?? args[0];
    // A resolver plugin replaces the compiler's built-in method binding resolver. Without one the value is
    // null and AotCompiler creates its default resolver itself.
    using var resolver =
        resolverPlugins.Length == 0 ? null : MethodResolverPlugin.Open(resolverPlugins[0], assembly, limits);
    // Without --objects=host64 the pointer width is 32 bits, also when no --objects option is given.
    using var compiler = new AotCompiler(
        assembly,
        objects,
        options.Contains("--objects=host64") ? 64 : 32,
        options.Contains("--optimize"),
        options.Contains("--usb-debug"),
        limits,
        resolver,
        resolverMode
    )
    {
        ParkInfiniteSleep = options.Contains("--park-infinite-sleep"),
    };
    // The debug map and the interop header are derived from the state the compilation left in the compiler, so
    // they are requested after Compile.
    var moduleText = compiler.Compile(args[1]);
    var debugMap = compiler.DebugMap();
    // The debug map is JSON. For a linked program, record which input assemblies (path, identity, hashes) the
    // merged assembly was made of.
    if (linked != null)
    {
        var map = System.Text.Json.Nodes.JsonNode.Parse(debugMap)!;
        map["inputAssemblies"] = System.Text.Json.JsonSerializer.SerializeToNode(linked.Inputs);
        debugMap = map.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }
    // null when the program has no marshalled imports, callbacks or exports; then no header is written.
    var interopHeader = compiler.InteropHeader();
    var output = Path.GetFullPath(args[2]);
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    // Compile fully before touching the output: rejected IL must never produce a partial module.
    File.WriteAllText(output, moduleText);
    File.WriteAllText(Path.ChangeExtension(output, ".nilframework.json"), debugMap);
    if (interopHeader != null)
        File.WriteAllText(Path.ChangeExtension(output, ".interop.h"), interopHeader);
    Console.WriteLine($"NilFramework: {args[1]} -> {output}");
    return 0;
}
// Expected failures: a refused input, a file that is not a valid PE image, or a file system error. They become
// one diagnostic line. Any other exception is a defect of the compiler and is left unhandled.
catch (Exception ex) when (ex is CompilationException or BadImageFormatException or IOException)
{
    Console.Error.WriteLine($"HA0001: {ex.Message}");
    return 1;
}
