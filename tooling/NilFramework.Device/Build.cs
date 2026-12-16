using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NilFramework.Device;

/// <summary>The tools a build needs, as found on this computer. Nothing is installed or changed.</summary>
internal static class Toolset
{
    private static readonly string[] Names =
    [
        "dotnet",
        "llvm-bin",
        "arm-toolchain",
        "pico-sdk",
        "picotool-dir",
        "ninja",
        "cmake",
        "vendor-root",
        "cmsis-core",
        "linker-cache",
        "esp-idf",
        "idf-python",
        "idf-tools",
        "workspace",
        "zephyr-python",
        "gdb",
        "jlink",
        "jlink-server",
        "openocd",
        "riscv-gcc",
        "riscv-gdb",
        "bearssl",
    ];

    public static Dictionary<string, string?> Discover() => Names.ToDictionary(name => name, Tools.Find);

    public static string[] Required(Profile profile) =>
        [
            "dotnet",
            "llvm-bin",
            .. profile.Platform == "ESP32" ? Array.Empty<string>() : ["arm-toolchain"],
            .. profile.Platform switch
            {
                "RP2354" => new[] { "pico-sdk", "picotool-dir", "ninja", "cmake" },
                "STM32" => ["vendor-root", "cmsis-core"],
                "ESP32" => ["esp-idf", "idf-python", "idf-tools"],
                "NRF54L15" => ["workspace", "zephyr-python"],
                _ => throw new DeviceException("Unsupported platform " + profile.Platform),
            },
        ];

    /// <summary>Which tools are missing and whether the pinned compiler versions are the ones installed.</summary>
    public static Dictionary<string, object?> Doctor(Profile profile, Dictionary<string, string?> tools, bool model)
    {
        string[] needed = model
            ? ["dotnet", "llvm-bin", profile.Platform == "ESP32" ? "riscv-gcc" : "arm-toolchain"]
            : Required(profile);
        List<string> missing = needed.Where(name => tools.GetValueOrDefault(name) is null).ToList();
        var versions = new List<Dictionary<string, object?>>();
        foreach (
            (string name, string argument, string expected) in new[]
            {
                ("dotnet", "--version", "10.0.404"),
                ("llvm-bin", "--version", "20.1.8"),
                ("arm-toolchain", "-dumpfullversion", "14.2.1"),
            }
        )
        {
            if (!needed.Contains(name) || tools.GetValueOrDefault(name) is not string path)
                continue;
            string program =
                name == "llvm-bin" ? Path.Combine(path, "clang.exe")
                : name == "arm-toolchain" ? Path.Combine(path, "bin", "arm-none-eabi-gcc.exe")
                : path;
            (int code, string output) = Processes.Run([program, argument], 15);
            versions.Add(
                new Dictionary<string, object?>
                {
                    ["tool"] = name,
                    ["versionMatches"] = code == 0 && output.Contains(expected, StringComparison.Ordinal),
                    ["expected"] = expected,
                }
            );
        }
        return new Dictionary<string, object?>
        {
            ["result"] =
                missing.Count == 0 && versions.All(version => (bool)version["versionMatches"]!) ? "pass" : "fail",
            ["tools"] = tools,
            ["missing"] = missing,
            ["versions"] = versions,
            ["note"] = "Tool discovery does not install drivers, accept vendor licenses, or contact a board",
        };
    }
}

/// <summary>
/// Building a device project: the managed code is compiled ahead of time and handed to the
/// vendor backend of the board's platform. The backends are separate programs; this class
/// proves what went into the build, so that a later load can tell a current build from a stale one.
/// </summary>
internal static partial class ProjectBuild
{
    /// <summary>Replaceable in tests: run one program with its output in a log file; a failure carries the end of the log.</summary>
    public static Action<IReadOnlyList<string>, string> Execute = (command, log) =>
    {
        var start = new ProcessStartInfo(command[0])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Sdk.Root,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in command.Skip(1))
            start.ArgumentList.Add(argument);
        int code;
        using (var stream = new StreamWriter(log, false, new UTF8Encoding(false)))
        {
            try
            {
                using Process process = Process.Start(start) ?? throw new System.ComponentModel.Win32Exception();
                void Append(object _, DataReceivedEventArgs line)
                {
                    if (line.Data is not null)
                        lock (stream)
                            stream.WriteLine(line.Data);
                }
                process.OutputDataReceived += Append;
                process.ErrorDataReceived += Append;
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();
                code = process.ExitCode;
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                throw new DeviceException($"{command[0]} could not be started: {error.Message}");
            }
        }
        if (code == 0)
            return;
        string text = File.ReadAllText(log);
        throw new DeviceException(log + ": " + (text.Length > 4500 ? text[^4500..] : text));
    };

    private static string Hash(string file) => Hashes.File(file);

    /// <summary>Point the project at this SDK and at the Python that runs the build backends.</summary>
    private static void BindSdk(string project, string python)
    {
        string local = Path.Combine(Path.GetDirectoryName(project)!, "nilframework.local.props");
        XElement root = File.Exists(local)
            ? XDocument.Load(local, LoadOptions.PreserveWhitespace).Root!
            : new XElement("Project");
        XElement group = root.Element("PropertyGroup") ?? Added(root, new XElement("PropertyGroup"));
        foreach (
            (string name, string value) in new[] { ("NilFrameworkRoot", Sdk.Root), ("NilFrameworkPython", python) }
        )
        {
            List<XElement> elements = root.Descendants(name).ToList();
            if (elements.Count == 0)
                elements.Add(Added(group, new XElement(name)));
            foreach (XElement element in elements)
                element.Value = value;
        }
        byte[] data = Encoding.UTF8.GetBytes(
            "<?xml version='1.0' encoding='utf-8'?>\n" + root.ToString(SaveOptions.DisableFormatting)
        );
        if (!File.Exists(local) || !File.ReadAllBytes(local).AsSpan().SequenceEqual(data))
            File.WriteAllBytes(local, data);
    }

    private static XElement Added(XElement parent, XElement child)
    {
        parent.Add(child);
        return child;
    }

    /// <summary>MSBuild evaluation JSON surrounded by diagnostic output.</summary>
    internal static JsonElement EvaluationJson(string text)
    {
        for (int offset = text.IndexOf('{'); offset >= 0; offset = text.IndexOf('{', offset + 1))
        {
            var reader = new Utf8JsonReader(
                Encoding.UTF8.GetBytes(text[offset..]),
                new JsonReaderOptions { AllowTrailingCommas = false }
            );
            try
            {
                if (!JsonDocument.TryParseValue(ref reader, out JsonDocument? document))
                    continue;
                using (document)
                    if (
                        document.RootElement.ValueKind == JsonValueKind.Object
                        && (
                            document.RootElement.TryGetProperty("Properties", out _)
                            || document.RootElement.TryGetProperty("Items", out _)
                        )
                    )
                        return document.RootElement.Clone();
            }
            catch (JsonException) { }
        }
        throw new DeviceException("MSBuild did not return evaluation JSON; inspect the evaluation log");
    }

    /// <summary>Every file outside the project folder that MSBuild reads for this project, with its hash.</summary>
    private static SortedDictionary<string, string> DependencyInputs(
        string project,
        string dotnet,
        string python,
        string output,
        string configuration
    )
    {
        string folder = Path.GetDirectoryName(project)!;
        string[] properties =
        [
            "-p:Configuration=" + configuration,
            "-p:NilFrameworkSkipNativeBuild=true",
            "-p:NilFrameworkRoot=" + Sdk.Root,
            "-p:NilFrameworkPython=" + python,
        ];
        string evaluation = Path.Combine(output, "dependency-evaluation.json");
        Execute(
            [
                dotnet,
                "msbuild",
                project,
                "-nologo",
                .. properties,
                "-getProperty:MSBuildAllProjects",
                "-getItem:Compile,EmbeddedResource,Content,None,AdditionalFiles,Reference,ProjectReference,NilFrameworkNativeSource,NilFrameworkNativeInclude,NilFrameworkNativeLibrary,NilFrameworkNativeArchive",
            ],
            evaluation
        );
        JsonElement data = EvaluationJson(File.ReadAllText(evaluation));
        var paths = new List<string>();
        if (
            data.TryGetProperty("Properties", out JsonElement found)
            && found.TryGetProperty("MSBuildAllProjects", out JsonElement all)
        )
            paths.AddRange((all.GetString() ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));
        if (data.TryGetProperty("Items", out JsonElement items))
            foreach (JsonProperty kind in items.EnumerateObject())
            foreach (JsonElement item in kind.Value.EnumerateArray())
            {
                string? Field(string name) =>
                    item.TryGetProperty(name, out JsonElement value)
                    && value.ValueKind == JsonValueKind.String
                    && value.GetString() != ""
                        ? value.GetString()
                        : null;
                // A None item that is neither copied nor generated from is editor state, not a build input.
                if (
                    kind.Name == "None"
                    && new[] { "CopyToOutputDirectory", "CopyToPublishDirectory", "Generator" }.All(key =>
                        Field(key) is null
                    )
                )
                    continue;
                if (Field("FullPath") is string full)
                    paths.Add(full);
                if (Field("HintPath") is string hint)
                    paths.Add(Path.IsPathRooted(hint) ? hint : Path.Combine(folder, hint));
            }
        // Preprocessing records imports even when they do not extend MSBuildAllProjects.
        string expanded = Path.Combine(output, "imports.xml");
        Execute(
            [dotnet, "msbuild", project, "-nologo", .. properties, "-preprocess:" + expanded],
            Path.Combine(output, "imports.log")
        );
        foreach (string line in File.ReadLines(expanded))
        {
            string value = line.Trim();
            if (AbsolutePath().IsMatch(value) && File.Exists(value))
                paths.Add(value);
        }
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string candidate in paths)
        {
            string path = Sdk.RealPath(candidate);
            if (Inside(path, output))
                continue;
            if (
                Inside(path, folder)
                && Path.GetRelativePath(folder, path)
                    .Split(Path.DirectorySeparatorChar)
                    .Any(part => part is "bin" or "obj")
            )
                continue;
            foreach (
                string file in Directory.Exists(path) ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                : File.Exists(path) ? [path]
                : []
            )
                result[file] = Hash(file);
        }
        return result;
    }

    private static bool Inside(string path, string folder) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(
            folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase
        );

    /// <summary>The compilers and build programs themselves.</summary>
    private static Dictionary<string, string> ToolInputs(Dictionary<string, string?> tools)
    {
        var paths = new List<string>();
        foreach (string key in new[] { "dotnet", "ninja", "cmake", "riscv-gcc" })
            if (tools.GetValueOrDefault(key) is string path)
                paths.Add(path);
        if (tools.GetValueOrDefault("llvm-bin") is string llvm)
            paths.AddRange(
                new[] { "clang.exe", "llc.exe", "ld.lld.exe", "lld-link.exe" }.Select(name => Path.Combine(llvm, name))
            );
        if (tools.GetValueOrDefault("arm-toolchain") is string arm)
            paths.AddRange(
                new[]
                {
                    "arm-none-eabi-gcc.exe",
                    "arm-none-eabi-ld.exe",
                    "arm-none-eabi-ar.exe",
                    "arm-none-eabi-objcopy.exe",
                }.Select(name => Path.Combine(arm, "bin", name))
            );
        return paths.Where(File.Exists).ToDictionary(Sdk.RealPath, Hash);
    }

    /// <summary>What the vendor compiler and Ninja read, from their own dependency records. No device is contacted.</summary>
    private static Dictionary<string, string> BackendInputs(
        string output,
        JsonElement backend,
        Dictionary<string, string?> tools
    )
    {
        string working = Sdk.RealPath(
            backend.TryGetProperty("compilerWorkingDirectory", out JsonElement directory)
            && directory.GetString() is string given
                ? given
                : Sdk.Root
        );
        var files = new Dictionary<string, string>();
        if (
            backend.TryGetProperty("inputFiles", out JsonElement recorded)
            && recorded.ValueKind == JsonValueKind.Object
        )
            foreach (JsonProperty entry in recorded.EnumerateObject())
                files[entry.Name] = entry.Value.GetString()!;
        var paths = new List<string>();
        if (backend.TryGetProperty("nativeSources", out JsonElement sources))
            paths.AddRange(sources.EnumerateArray().Select(source => source.GetString()!));
        if (!Directory.Exists(output))
            return files;
        paths.AddRange(Directory.EnumerateFiles(output, "*.ld", SearchOption.AllDirectories));
        foreach (string dependencyFile in Directory.EnumerateFiles(output, "*.d", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(dependencyFile).Replace("\r\n", "\n").Replace("\\\n", " ");
            int split = text.IndexOf(": ", StringComparison.Ordinal);
            if (split < 0)
                continue;
            foreach (string value in UnescapedSpace().Split(text[(split + 2)..].Trim()))
            {
                if (value.Length == 0)
                    continue;
                string path = MakeEscape().Replace(value, "$1").Replace("$$", "$");
                paths.Add(Path.IsPathRooted(path) ? path : Path.Combine(working, path));
            }
        }
        string? ninja = tools.GetValueOrDefault("ninja");
        int number = 0;
        foreach (string marker in Directory.EnumerateFiles(output, ".ninja_deps", SearchOption.AllDirectories))
        {
            if (ninja is null)
                throw new DeviceException("Ninja is required to record vendor build dependencies");
            string folder = Path.GetDirectoryName(marker)!,
                log = Path.Combine(output, $"input-deps-{number++}.log");
            Execute([ninja, "-C", folder, "-t", "deps"], log);
            foreach (string line in File.ReadLines(log))
                if (line.Trim().Length > 0 && char.IsWhiteSpace(line[0]))
                    paths.Add(Path.IsPathRooted(line.Trim()) ? line.Trim() : Path.Combine(folder, line.Trim()));
        }
        foreach (string candidate in paths)
        {
            string path = Sdk.RealPath(candidate);
            if (!File.Exists(path))
                throw new DeviceException("Backend dependency is missing: " + path);
            files[path] = Hash(path);
        }
        return files;
    }

    /// <summary>An unconditional true project property, read without evaluating MSBuild.</summary>
    private static bool ProjectFlag(string project, string name) =>
        XDocument
            .Load(project)
            .Descendants(name)
            .Any(node =>
                node.Attribute("Condition") is null
                && node.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)
            );

    private static JsonElement ReadJson(string file)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
        return document.RootElement.Clone();
    }

    private static bool Unchanged(IReadOnlyDictionary<string, string> files) =>
        files.All(entry => File.Exists(entry.Key) && Hash(entry.Key) == entry.Value);

    public static Dictionary<string, object?> Run(
        string projectPath,
        string outputPath,
        string configuration,
        bool model
    )
    {
        (string project, Profile profile) = Project.Load(projectPath);
        project = Sdk.RealPath(project);
        string folder = Path.GetDirectoryName(project)!,
            output = Path.GetFullPath(outputPath),
            root = Sdk.Root;
        if (Inside(output, folder) || Inside(output, root))
            throw new DeviceException("Use an external build directory");
        Directory.CreateDirectory(output);
        output = Sdk.RealPath(output);
        string reportFile = Path.Combine(output, "device-build.json");
        File.WriteAllBytes(
            reportFile,
            CanonicalJson.Bytes(new Dictionary<string, object?> { ["result"] = "building" })
        );
        try
        {
            Dictionary<string, object?> result = Build(project, profile, output, configuration, model);
            File.WriteAllBytes(reportFile, CanonicalJson.Bytes(result));
            return result;
        }
        catch (Exception error)
            when (error
                    is DeviceException
                        or IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or KeyNotFoundException
                        or InvalidOperationException
            )
        {
            File.WriteAllBytes(
                reportFile,
                CanonicalJson.Bytes(
                    new Dictionary<string, object?> { ["result"] = "fail", ["message"] = error.Message }
                )
            );
            throw new DeviceException(error.Message);
        }
    }

    private static Dictionary<string, object?> Build(
        string project,
        Profile profile,
        string output,
        string configuration,
        bool model
    )
    {
        string folder = Path.GetDirectoryName(project)!,
            root = Sdk.Root,
            platform = profile.Platform;
        Dictionary<string, string?> tools = Toolset.Discover();
        Dictionary<string, object?> status = Toolset.Doctor(profile, tools, model);
        if ((string)status["result"]! != "pass")
            throw new DeviceException("Toolchain is not ready: " + JsonSerializer.Serialize(status));
        string python = Tools.Find("python")
            ?? throw new DeviceException(
                "The build backends need Python; set its path (nilframework.pythonPath in the editor, or \"python\" in the tool settings)"
            );
        string Tool(string name) =>
            tools.GetValueOrDefault(name) ?? throw new DeviceException("The " + name + " tool path is missing");
        string Script(string name) => Path.Combine(root, "tooling", name);
        JsonElement deviceLock = ReadJson(Path.Combine(folder, "nilframework.device.json"));

        BindSdk(project, python);
        string sdkBefore = Sdk.Identity();
        SortedDictionary<string, string> dependencies = DependencyInputs(
            project,
            Tool("dotnet"),
            python,
            output,
            configuration
        );
        foreach ((string file, string hash) in ToolInputs(tools))
            dependencies[file] = hash;
        SortedDictionary<string, string> before = BuildReport.SourceInputs(project);
        List<string> common =
        [
            "--dotnet",
            Tool("dotnet"),
            "--llvm-bin",
            Tool("llvm-bin"),
            .. tools.GetValueOrDefault("arm-toolchain") is string arm ? new[] { "--arm-toolchain", arm } : [],
        ];
        string profileHash = CanonicalJson.Sha256(profile.Json);
        object identity = new Dictionary<string, object?>
        {
            ["format"] = 1,
            ["boardId"] = profile.Id,
            ["revision"] = profile.Revision,
            ["profileHash"] = profileHash,
            ["runtimeAbi"] = 5,
            ["buildId"] = CanonicalJson.Sha256(
                new Dictionary<string, object?>
                {
                    ["configuration"] = configuration,
                    ["sourceInputs"] = before,
                    ["sdkIdentity"] = sdkBefore,
                    ["dependencyInputs"] = dependencies,
                }
            ),
        };
        string native = Path.Combine(output, "native"),
            elf;
        JsonElement backend;
        string? uf2 = null;
        string Saved(string name, object value)
        {
            string file = Path.Combine(output, name);
            File.WriteAllBytes(file, CanonicalJson.Bytes(value));
            return file;
        }
        void RequirePlatform(JsonElement report)
        {
            if (!report.TryGetProperty("platform", out JsonElement built) || built.GetString() != platform)
                throw new DeviceException("Project platform differs from its locked device profile");
        }

        if (model || platform == "RP2354")
        {
            List<string> command =
            [
                python,
                Script("build-native-project.py"),
                "--project",
                project,
                "--output",
                native,
                "--configuration",
                configuration,
                "--target",
                model ? (platform == "ESP32" ? "model-riscv" : "model-arm") : "rp2350",
                .. common,
            ];
            // The RP2350 firmware writes the text of Console and Debug to its USB serial port.
            if (!model)
                command.Add("--board-console");
            if (model && platform == "ESP32")
                command.AddRange([
                    "--riscv-gcc",
                    tools.GetValueOrDefault("riscv-gcc")
                        ?? throw new DeviceException("ESP32-C6 CPU models require the RISC-V toolchain from ESP-IDF"),
                ]);
            if (model)
                command.Add("--run-model");
            else
            {
                command.AddRange([
                    "--board",
                    Saved("hardware.json", profile.Json.GetProperty("hardware")),
                    "--device-identity",
                    Saved("device_identity.json", identity),
                ]);
                foreach (string key in new[] { "pico-sdk", "picotool-dir", "ninja", "cmake" })
                    command.AddRange(["--" + key, Tool(key)]);
            }
            Execute(command, Path.Combine(output, "build.log"));
            backend = ReadJson(Path.Combine(native, "build-report.json"));
            elf = backend.GetProperty("artifact").GetString()!;
            uf2 =
                backend.TryGetProperty("uf2", out JsonElement image) && image.ValueKind == JsonValueKind.String
                    ? image.GetString()
                    : null;
            RequirePlatform(backend);
            if (
                backend.TryGetProperty("deviceIdentity", out JsonElement reported)
                && reported.ValueKind == JsonValueKind.Object
            )
                identity = reported;
        }
        else
        {
            // Debug firmware for families that can host the cooperative agent gets it when the project enables it.
            bool agent =
                configuration == "Debug"
                && platform == "STM32"
                && Stm32Agent.Transport(profile.Id, profile.Family) is not null;
            string aot = Path.Combine(output, "aot"),
                aotReport = Path.Combine(aot, "build-report.json");
            Execute(
                [
                    python,
                    Script("build-native-project.py"),
                    "--project",
                    project,
                    "--output",
                    aot,
                    "--configuration",
                    configuration,
                    "--target",
                    "model-arm",
                    "--emit-only",
                    .. agent ? new[] { "--debug-agent" } : [],
                    // The ESP32 and STM32 firmware provide a console for the text of Console and Debug; a board without one keeps the text.
                    .. platform is "ESP32" or "STM32" ? new[] { "--board-console" } : [],
                    .. common,
                ],
                Path.Combine(output, "aot.log")
            );
            JsonElement emitted = ReadJson(aotReport);
            RequirePlatform(emitted);
            agent =
                agent
                && emitted.TryGetProperty("debugAgent", out JsonElement carried)
                && carried.ValueKind == JsonValueKind.True;
            if (platform is "STM32" or "ESP32")
            {
                List<string> command =
                [
                    python,
                    Script("build-peripheral-board.py"),
                    "--board",
                    profile.Id,
                    "--profile-json",
                    Saved("profile.json", profile.Json),
                    "--aot-report",
                    aotReport,
                    "--output",
                    native,
                    "--configuration",
                    configuration,
                    .. common,
                ];
                if (agent)
                    command.AddRange(["--debug-agent", "--device-identity", Saved("device_identity.json", identity)]);
                if (ProjectFlag(project, "NilFrameworkBootloader"))
                    command.Add("--bootloader");
                if (ProjectFlag(project, "NilFrameworkNetwork"))
                {
                    if (platform != "ESP32")
                        throw new DeviceException("NilFrameworkNetwork is available for ESP32-C6 boards only");
                    command.Add("--network");
                }
                if (ProjectFlag(project, "NilFrameworkTls"))
                {
                    if (platform != "ESP32" || !ProjectFlag(project, "NilFrameworkNetwork"))
                        throw new DeviceException("NilFrameworkTls needs NilFrameworkNetwork on an ESP32-C6 board");
                    command.AddRange([
                        "--tls",
                        "--bearssl",
                        tools.GetValueOrDefault("bearssl")
                            ?? throw new DeviceException(
                                "NilFrameworkTls needs the BearSSL sources: run prepare-tools for this board, or clone https://www.bearssl.org/git/BearSSL at commit 7bea48e5e850ab4cafbe68d3765cdaba13a86d6f and name the folder as the tool \"bearssl\""
                            ),
                    ]);
                }
                if (Directory.Exists(native))
                    command.Add("--resume");
                foreach (
                    string key in platform == "STM32"
                        ? new[] { "vendor-root", "cmsis-core", "linker-cache" }
                        : ["esp-idf", "idf-python", "idf-tools"]
                )
                    if (tools.GetValueOrDefault(key) is string path)
                        command.AddRange(["--" + key, path]);
                Execute(command, Path.Combine(output, "build.log"));
                backend = ReadJson(Path.Combine(native, "report.json"));
                elf = Path.Combine(
                    native,
                    platform == "STM32" ? "firmware.elf" : Path.Combine("firmware", "nilframework_c6_peripherals.elf")
                );
            }
            else
            {
                Execute(
                    [
                        python,
                        Script("build-nrf54l15.py"),
                        "--output",
                        native,
                        "--aot-report",
                        aotReport,
                        .. common,
                        "--workspace",
                        Tool("workspace"),
                        "--zephyr-python",
                        Tool("zephyr-python"),
                    ],
                    Path.Combine(output, "build.log")
                );
                backend = ReadJson(Path.Combine(native, "build-report.json"));
                elf = Path.Combine(native, "firmware", "zephyr", "zephyr.elf");
            }
        }

        if (
            !before.SequenceEqual(BuildReport.SourceInputs(project))
            || sdkBefore != Sdk.Identity()
            || !Unchanged(dependencies)
        )
            throw new DeviceException("Build inputs changed during build; rebuild before loading");
        foreach ((string file, string hash) in BackendInputs(native, backend, tools))
            dependencies[file] = hash;
        string emittedReport = Path.Combine(output, "aot", "build-report.json");
        if (
            File.Exists(emittedReport)
            && ReadJson(emittedReport).TryGetProperty("inputFiles", out JsonElement inputs)
            && inputs.ValueKind == JsonValueKind.Object
        )
            foreach (JsonProperty entry in inputs.EnumerateObject())
                dependencies[entry.Name] = entry.Value.GetString()!;
        if (!File.Exists(elf))
            throw new DeviceException("Backend did not produce an ELF");
        var assets = new List<string> { elf };
        string map = Path.ChangeExtension(elf, ".nilframework.json");
        if (File.Exists(map))
            assets.Add(map);
        if (uf2 is not null)
            assets.Add(uf2);
        if (platform == "ESP32" && !model)
        {
            string firmware = Path.GetFullPath(Path.Combine(native, "firmware")),
                arguments = Path.Combine(firmware, "flasher_args.json");
            assets.Add(arguments);
            foreach (JsonProperty entry in ReadJson(arguments).GetProperty("flash_files").EnumerateObject())
            {
                string file = Path.GetFullPath(Path.Combine(firmware, entry.Value.GetString()!));
                if (!Inside(file, firmware))
                    throw new DeviceException("ESP SDK flash layout escaped its output directory");
                assets.Add(file);
            }
        }
        return new Dictionary<string, object?>
        {
            ["format"] = 1,
            ["result"] = "pass",
            ["project"] = project,
            ["configuration"] = configuration,
            ["model"] = model,
            ["profileLock"] = deviceLock,
            ["profileHash"] = profileHash,
            ["sourceInputs"] = before,
            ["sdkIdentity"] = sdkBefore,
            ["dependencyInputs"] = dependencies,
            ["identity"] = identity,
            ["artifact"] = elf,
            ["artifactSha256"] = Hash(elf),
            ["uf2"] = uf2,
            ["backendOutput"] = native,
            ["runtimeAbi"] = 5,
            ["flashed"] = false,
            ["backendReport"] = backend,
            ["assets"] = assets.ToDictionary(file => file, Hash),
        };
    }

    [GeneratedRegex(@"^(?:[A-Za-z]:[\\/]|/)")]
    private static partial Regex AbsolutePath();

    [GeneratedRegex(@"(?<!\\)\s+")]
    private static partial Regex UnescapedSpace();

    [GeneratedRegex(@"\\([ #\\])")]
    private static partial Regex MakeEscape();
}
