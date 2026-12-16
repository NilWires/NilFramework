using System.Text.Json;
using NilFramework.Device;

// Device workflow for NilFramework boards: who is connected, and loading a verified build.
// Every command prints one JSON object. Nothing touches a board unless the command says so:
// "identify" asks exactly the named port, and "flash" only plans until --execute is given.
return Cli.Run(args, Console.Out, Console.Error);

internal static class Cli
{
    private const string Usage = """
        nilframework-device <command> [options]

          profiles [--catalog <registry folder>]
              List the boards offered for new projects.
          registry-fetch --registry-url <https Git URL> --registry-commit <full commit>
              Bring one pinned commit of a board registry into the cache and validate it.
          create --board <id> --name <Identifier> --output <new folder> [--version <x.y.z>] [--revision <name>]
                 [--catalog <registry folder> | --registry-url <https Git URL> --registry-commit <full commit>]
              Create a device project locked to one board profile.
          pinout (--board <id> | --project <folder or .csproj>) [--version <x.y.z>] [--revision <name>] [--catalog <registry folder>]
              The connector map of a board and the pins the build uses. No board is contacted.
          doctor (--board <id> | --project <folder or .csproj>) [--model]
              Which build tools are found and whether the pinned compiler versions are installed.
          prepare-tools (--board <id> | --project <folder or .csproj>) [--model]
              Install the build tools that are missing into the NilFramework cache, each pinned by
              hash or commit. PATH, drivers and vendor license agreements are not touched.
          install-llvm --output <new folder>
              Install only the pinned LLVM.
          build --project <folder or .csproj> --output <folder outside the project and the SDK> [--configuration Debug|Release] [--model]
              Build the project for its board, or for the CPU model with --model. No board is needed.
          verify --report <device-build.json>
              Whether the build is current: same SDK, sources, profile and untouched artifacts.
          detect [--project <project folder or .csproj>] [--serial <serial or device id>] [--verify [--connection <kind>]]
              List connected devices the project can use. Passive: no device is contacted.
              With --verify, the one matching device is asked, read-only, whether it is the
              project's board (running firmware) or chip (ST-LINK).
          identify --port COMn
              Ask the firmware on one serial port who it is. Read-only.
          flash --report <device-build.json> [--serial <serial or device id>] [--connection <kind>] [--execute]
              Load the build into the one matching device from the list. Connection kinds here:
              usb-dfu (the chip's USB loader, started with the BOOT button),
              serial (running Debug firmware: it identifies the board and restarts into the loader) and
              stlink-swd (an ST-LINK probe through OpenOCD; the chip is checked first),
              uf2 (an RP2350 in its ROM loader, started with the BOOTSEL button) and
              usb-agent (an RP2350 running firmware: it is restarted into the ROM loader),
              esp-usb-jtag and esp-rom-uart (an ESP32-C6 through its own USB port or a USB-UART bridge),
              jlink-swd (an nRF54L15 behind a SEGGER J-Link; the chip is checked first).
          flash --report <device-build.json> --port COMn [--execute] [--bootloader-ready]
              The same through running firmware on a serial port named directly.
              --bootloader-ready: a person has put a blank or silent board into its chip
              loader; then only the chip type can be checked.
          install-bootloader (--board <id> | --project <folder or .csproj>) --port COMn [--output <folder>] [--execute] [--bootloader-ready]
              Build the NilFramework bootloader for the board and write it through the chip's
              serial loader. The application on the board must then be rebuilt for the bootloader.
          logs --port COMn [--execute]
          logs --report <device-build.json> [--serial ...] [--connection <kind>] [--execute]
              With --execute, copy what the board prints on its serial port until interrupted.
          debug-plan --report <device-build.json> [--serial ...] [--connection <kind>] [--execute]
              Print the debug configuration for the build; with --execute, first check the board
              (serial: it runs this build; stlink-swd: it carries the project's chip).

        Every command accepts --tools <file>: a JSON object of tool paths (openocd, gdb, ...) that
        win over the saved ones.

        Without --execute, flash, debug-plan, install-bootloader and logs print the plan; no device is contacted.
        """;

    public static int Run(string[] args, TextWriter output, TextWriter errors)
    {
        try
        {
            Dictionary<string, object?> result = Dispatch(args);
            output.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return (result.TryGetValue("result", out object? status) ? status as string : "pass") == "pass" ? 0 : 2;
        }
        catch (Exception error)
            when (error
                    is DeviceException
                        or IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or KeyNotFoundException
            )
        {
            errors.WriteLine(
                JsonSerializer.Serialize(
                    new Dictionary<string, object?> { ["result"] = "fail", ["message"] = error.Message }
                )
            );
            return 1;
        }
    }

    /// <summary>
    /// An executed operation leaves its outcome beside the build report: "running" before the
    /// board is touched, then the result or the failure. An interrupted load stays visible.
    /// </summary>
    private static Dictionary<string, object?> Recorded(
        string action,
        string reportFile,
        bool execute,
        Func<Dictionary<string, object?>> body
    )
    {
        if (!execute || !File.Exists(reportFile))
            return body();
        string receipt = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(reportFile))!,
            "last-device-operation.json"
        );
        void Save(Dictionary<string, object?> state)
        {
            using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(state));
            File.WriteAllBytes(receipt, CanonicalJson.Bytes(document.RootElement));
        }
        Save(
            new()
            {
                ["result"] = "running",
                ["action"] = action,
                ["flashed"] = false,
            }
        );
        try
        {
            Dictionary<string, object?> result = body();
            Save(result);
            return result;
        }
        catch (Exception error)
        {
            Save(
                new()
                {
                    ["result"] = "fail",
                    ["action"] = action,
                    ["message"] = error.Message,
                    ["flashed"] = false,
                }
            );
            throw;
        }
    }

    /// <summary>How to start this program again: itself, or the .NET host with this program's file.</summary>
    private static List<string> Self()
    {
        string host = Environment.ProcessPath ?? "nilframework-device";
        string? program = System.Reflection.Assembly.GetEntryAssembly()?.Location;
        return
            Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(program)
            ? [host, program]
            : [host];
    }

    private static Dictionary<string, object?> Dispatch(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
            throw new DeviceException(Usage);
        string command = args[0];
        var options = new Dictionary<string, string?>();
        for (int index = 1; index < args.Length; index++)
        {
            string name = args[index];
            if (name is "--execute" or "--verify" or "--bootloader-ready" or "--model")
            {
                options[name] = null;
                continue;
            }
            if (
                name
                    is not (
                        "--port"
                        or "--report"
                        or "--connection"
                        or "--serial"
                        or "--project"
                        or "--board"
                        or "--output"
                        or "--tools"
                        or "--name"
                        or "--version"
                        or "--revision"
                        or "--configuration"
                        or "--catalog"
                        or "--registry-url"
                        or "--registry-commit"
                    )
                || index + 1 >= args.Length
            )
                throw new DeviceException($"Unknown or incomplete option {name}\n{Usage}");
            options[name] = args[++index];
        }
        string? Value(string name) => options.GetValueOrDefault(name);
        bool execute = options.ContainsKey("--execute"),
            loaderReady = options.ContainsKey("--bootloader-ready");
        if (Value("--tools") is string tools)
            Tools.UseOverrides(tools);
        switch (command)
        {
            case "unpack":
                // Development aid: unpack one archive with the checks tool installation applies.
                Prepare.Unpack(
                    Value("--project")
                        ?? throw new DeviceException("unpack requires --project <archive> and --output <new folder>"),
                    Value("--output") ?? throw new DeviceException("unpack requires --output")
                );
                return new Dictionary<string, object?> { ["result"] = "pass" };
            case "check-profiles":
            {
                // Development aid: the verdict of the profile check for every JSON file of a folder.
                var verdicts = new SortedDictionary<string, object?>(StringComparer.Ordinal);
                foreach (
                    string file in Directory.EnumerateFiles(
                        Value("--project") ?? throw new DeviceException("check-profiles requires --project <folder>"),
                        "*.json"
                    )
                )
                {
                    try
                    {
                        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
                        ProfileCheck.Check(document.RootElement);
                        verdicts[Path.GetFileName(file)] = null;
                    }
                    catch (Exception error) when (error is DeviceException or JsonException)
                    {
                        verdicts[Path.GetFileName(file)] = error.Message;
                    }
                }
                return new Dictionary<string, object?> { ["result"] = "pass", ["verdicts"] = verdicts };
            }
            case "profiles":
                return new Dictionary<string, object?> { ["profiles"] = Registry.Selectable(Value("--catalog")) };
            case "registry-fetch":
            {
                (string catalog, Dictionary<string, object?> registry) = Registry.Fetch(
                    Value("--registry-url")
                        ?? throw new DeviceException("registry-fetch requires --registry-url and --registry-commit"),
                    Value("--registry-commit")
                        ?? throw new DeviceException("registry-fetch requires --registry-url and --registry-commit")
                );
                return new Dictionary<string, object?>
                {
                    ["result"] = "pass",
                    ["catalog"] = catalog,
                    ["registry"] = registry,
                };
            }
            case "create":
            {
                string? output = Value("--output"),
                    name = Value("--name"),
                    board = Value("--board");
                if (output is null || name is null || board is null)
                    throw new DeviceException("create requires --output, --name and --board");
                string? source = Value("--catalog");
                Dictionary<string, object?>? pinned = null;
                if (Value("--registry-url") is string url)
                    (source, pinned) = Registry.Fetch(
                        url,
                        Value("--registry-commit")
                            ?? throw new DeviceException("--registry-url requires --registry-commit")
                    );
                return NewProject.Create(output, name, board, Value("--version"), Value("--revision"), source, pinned);
            }
            case "pinout":
                return Pinout.Report(
                    Value("--project") is string folder
                        ? Project.Load(folder).Profile
                        : Registry.Select(
                            Value("--board") ?? "nucleo-g491re",
                            Value("--version"),
                            Value("--revision"),
                            Value("--catalog")
                        )
                );
            case "doctor":
            {
                Profile profile = Value("--project") is string chosen
                    ? Project.Load(chosen).Profile
                    : Registry.Select(
                        Value("--board") ?? "olimex-rp2350-pico2-xl",
                        Value("--version"),
                        Value("--revision")
                    );
                return Toolset.Doctor(profile, Toolset.Discover(), options.ContainsKey("--model"));
            }
            case "prepare-tools":
            {
                Profile profile = Value("--project") is string prepared
                    ? Project.Load(prepared).Profile
                    : Registry.Select(
                        Value("--board") ?? "olimex-rp2350-pico2-xl",
                        Value("--version"),
                        Value("--revision")
                    );
                return Prepare.Tools(profile, options.ContainsKey("--model"));
            }
            case "install-llvm":
                return Prepare.InstallLlvm(
                    Value("--output") ?? throw new DeviceException("install-llvm requires --output")
                );
            case "build":
            {
                string project = Value("--project")
                    ?? throw new DeviceException("build requires --project and external --output");
                string output = Value("--output")
                    ?? throw new DeviceException("build requires --project and external --output");
                string configuration = Value("--configuration") ?? "Debug";
                if (configuration is not ("Debug" or "Release"))
                    throw new DeviceException("--configuration must be Debug or Release");
                return ProjectBuild.Run(project, output, configuration, options.ContainsKey("--model"));
            }
            case "verify":
            {
                BuildReport verified = BuildReport.Verified(
                    Value("--report") ?? throw new DeviceException("verify requires --report")
                );
                return new Dictionary<string, object?> { ["result"] = "pass", ["report"] = verified.Json };
            }
            case "detect":
            {
                Profile? profile = Value("--project") is string project ? Project.Load(project).Profile : null;
                Dictionary<string, object?> found = Devices.Detect(profile, Value("--serial"), Inventory.Read());
                if (!options.ContainsKey("--verify"))
                    return found;
                if (profile is null)
                    throw new DeviceException("detect --verify requires --project; no target was contacted");
                Dictionary<string, object?> chosen;
                try
                {
                    chosen = Devices.Choose(found, Value("--serial"), Value("--connection"));
                }
                catch (DeviceException)
                {
                    throw new DeviceException(
                        "Choose one matching device with --serial and --connection; no target was contacted"
                    );
                }
                chosen["mcuVerification"] = Operations.Verify(chosen, profile);
                found["passive"] = false;
                return found;
            }
            case "identify":
            {
                // Active by nature: one query to exactly the named port, never a scan.
                string port = Value("--port") ?? throw new DeviceException("identify requires --port");
                Identification found = Agent.Identify(port);
                var result = new Dictionary<string, object?>
                {
                    ["result"] = "pass",
                    ["status"] = found.Status,
                    ["port"] = found.Port,
                };
                if (found.Identity is not null)
                    result["identity"] = found.Identity;
                if (found.Reason is not null)
                    result["reason"] = found.Reason;
                return result;
            }
            case "flash":
            {
                string reportFile = Value("--report") ?? throw new DeviceException("flash requires --report");
                return Recorded("flash", reportFile, execute, () =>
                {
                    BuildReport report = BuildReport.Verified(reportFile);
                    if (Value("--port") is null)
                        return Operations.Run("flash", report, Value("--serial"), Value("--connection"), execute);
                    return Loading.ThroughRunningFirmware(report, Value("--port")!, execute, loaderReady);
                });
            }
            case "install-bootloader":
            {
                string port = Value("--port") ?? throw new DeviceException("install-bootloader requires --port");
                Profile profile = Value("--project") is string project
                    ? Project.Load(project).Profile
                    : Registry.Select(
                        Value("--board")
                            ?? throw new DeviceException("install-bootloader requires --board or --project"),
                        Value("--version"),
                        Value("--revision")
                    );
                return Loading.InstallBooter(
                    profile,
                    port,
                    Value("--output") ?? Path.Combine(Sdk.CacheRoot, "booter", profile.Id),
                    execute,
                    loaderReady
                );
            }
            case "logs":
            {
                string? port = Value("--port");
                var plan = new Dictionary<string, object?> { ["result"] = "pass", ["baudRate"] = 115200 };
                if (port is null)
                {
                    BuildReport report = BuildReport.Verified(
                        Value("--report") ?? throw new DeviceException("logs requires --port or --report")
                    );
                    Dictionary<string, object?> device = Devices.Choose(
                        Devices.Detect(report.Profile, null, Inventory.Read()),
                        Value("--serial"),
                        Value("--connection")
                    );
                    port = Operations.Port(device);
                    plan["device"] = device;
                }
                plan["port"] = port;
                plan["command"] = (List<string>)[.. Self(), "logs", "--port", port, "--execute"];
                if (execute)
                    Logs.Copy(port, Console.OpenStandardOutput());
                return plan;
            }
            case "debug-plan":
            {
                string reportFile = Value("--report") ?? throw new DeviceException("debug-plan requires --report");
                return Recorded("debug-plan", reportFile, execute, () =>
                    Operations.Run(
                        "debug-plan",
                        BuildReport.Verified(reportFile),
                        Value("--serial"),
                        Value("--connection"),
                        execute
                    )
                );
            }
            default:
                throw new DeviceException($"Unknown command {command}\n{Usage}");
        }
    }
}
