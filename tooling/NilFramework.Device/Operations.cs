using System.Text.Json;

namespace NilFramework.Device;

/// <summary>Programs outside this tool that an operation needs; found, never installed or changed.</summary>
internal static class Tools
{
    /// <summary>Choices given for this run (--tools), for example the editor's settings; they win over saved ones.</summary>
    public static Dictionary<string, string> Overrides = [];

    public static void UseOverrides(string file)
    {
        try
        {
            using JsonDocument settings = JsonDocument.Parse(File.ReadAllBytes(file));
            Overrides = settings
                .RootElement.EnumerateObject()
                .Where(entry => entry.Value.ValueKind == JsonValueKind.String && entry.Value.GetString() != "")
                .ToDictionary(entry => entry.Name, entry => entry.Value.GetString()!);
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidOperationException)
        {
            throw new DeviceException("The tool settings file cannot be read: " + error.Message);
        }
    }

    /// <summary>
    /// A file or folder. A choice given for this run wins, then a saved choice in the
    /// NilFramework cache; otherwise the environment, PATH and the usual install places.
    /// </summary>
    /// <summary>Tests turn this off, so that what is installed on the computer that runs them does not decide their outcome.</summary>
    public static bool LookOnThisComputer = true;

    public static string? Find(string name)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string?> { Overrides.GetValueOrDefault(name) };
        string saved = Path.Combine(Sdk.CacheRoot, "tools.json");
        if (File.Exists(saved))
        {
            using JsonDocument settings = JsonDocument.Parse(File.ReadAllBytes(saved));
            if (
                settings.RootElement.TryGetProperty(name, out JsonElement value)
                && value.ValueKind == JsonValueKind.String
            )
                candidates.Add(value.GetString());
        }
        if (!LookOnThisComputer)
            return Existing(candidates);
        string pico = Path.Combine(home, ".pico-sdk");
        switch (name)
        {
            case "dotnet":
                candidates.Add(OnPath("dotnet.exe"));
                candidates.Add(Path.Combine(home, ".dotnet", "dotnet.exe"));
                break;
            case "python":
                candidates.Add(OnPath("python.exe"));
                break;
            case "llvm-bin":
                candidates.Add(Environment.GetEnvironmentVariable("NILFRAMEWORK_LLVM_BIN"));
                break;
            case "pico-sdk":
                candidates.Add(Environment.GetEnvironmentVariable("PICO_SDK_PATH"));
                candidates.Add(Path.Combine(pico, "sdk", "2.2.0"));
                break;
            case "ninja":
                candidates.Add(OnPath("ninja.exe"));
                candidates.Add(Path.Combine(pico, "ninja", "v1.12.1", "ninja.exe"));
                break;
            case "cmake":
                candidates.Add(OnPath("cmake.exe"));
                break;
            case "esp-idf":
                candidates.Add(Environment.GetEnvironmentVariable("IDF_PATH"));
                candidates.Add(@"C:\esp\v6.1\esp-idf");
                break;
            case "workspace":
                candidates.Add(Environment.GetEnvironmentVariable("NILFRAMEWORK_ZEPHYR_WORKSPACE"));
                break;
            case "zephyr-python":
                candidates.Add(Environment.GetEnvironmentVariable("NILFRAMEWORK_ZEPHYR_PYTHON"));
                break;
            case "riscv-gcc" or "riscv-gdb":
                // The newest compiler or debugger under the ESP-IDF tools folder.
                if (Find("idf-tools") is string idf)
                    candidates.Add(
                        Directory
                            .EnumerateFiles(
                                idf,
                                name == "riscv-gcc" ? "riscv32-esp-elf-gcc.exe" : "riscv32-esp-elf-gdb.exe",
                                SearchOption.AllDirectories
                            )
                            .Order(StringComparer.Ordinal)
                            .LastOrDefault()
                    );
                break;
        }
        if (name == "gdb")
        {
            candidates.Add(OnPath("arm-none-eabi-gdb.exe"));
            candidates.Add(Path.Combine(home, ".pico-sdk", "toolchain", "14_2_Rel1", "bin", "arm-none-eabi-gdb.exe"));
        }
        if (name == "openocd")
        {
            candidates.Add(OnPath("openocd.exe"));
            string installed = Path.Combine(home, ".pico-sdk", "openocd");
            if (Directory.Exists(installed))
                candidates.Add(
                    Directory
                        .EnumerateDirectories(installed)
                        .Order(StringComparer.Ordinal)
                        .Select(folder => Path.Combine(folder, "openocd.exe"))
                        .LastOrDefault(File.Exists)
                );
        }
        if (name == "arm-toolchain")
        {
            candidates.Add(Environment.GetEnvironmentVariable("PICO_TOOLCHAIN_PATH"));
            candidates.Add(Path.Combine(home, ".pico-sdk", "toolchain", "14_2_Rel1"));
        }
        if (name == "picotool-dir")
        {
            candidates.Add(Environment.GetEnvironmentVariable("picotool_DIR"));
            candidates.Add(Path.Combine(home, ".pico-sdk", "picotool", "2.2.0-a4", "picotool"));
        }
        string espressif = Path.Combine(home, ".espressif");
        if (name == "idf-tools")
            candidates.Add(Path.Combine(espressif, "tools"));
        if (name == "idf-python" && Directory.Exists(Path.Combine(espressif, "python_env")))
            candidates.Add(
                Directory
                    .EnumerateDirectories(Path.Combine(espressif, "python_env"))
                    .Order(StringComparer.Ordinal)
                    .Select(folder => Path.Combine(folder, "Scripts", "python.exe"))
                    .LastOrDefault(File.Exists)
            );
        string segger = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "SEGGER",
            "JLink"
        );
        if (name == "jlink")
        {
            candidates.Add(OnPath("JLink.exe"));
            candidates.Add(Path.Combine(segger, "JLink.exe"));
        }
        if (name == "jlink-server")
        {
            candidates.Add(OnPath("JLinkGDBServerCL.exe"));
            candidates.Add(Path.Combine(segger, "JLinkGDBServerCL.exe"));
        }
        if (name == "vendor-root")
            candidates.Add(Environment.GetEnvironmentVariable("NILFRAMEWORK_STM32_VENDOR_ROOT"));
        if (name == "cmsis-core")
            candidates.Add(Environment.GetEnvironmentVariable("NILFRAMEWORK_CMSIS_CORE"));
        return Existing(candidates);
    }

    private static string? Existing(List<string?> candidates) =>
        candidates
            .Where(path => !string.IsNullOrEmpty(path) && (File.Exists(path) || Directory.Exists(path)))
            .Select(path => Path.GetFullPath(path!))
            .FirstOrDefault();

    private static string? OnPath(string file) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => Path.Combine(folder, file))
            .FirstOrDefault(File.Exists);
}

/// <summary>An operation on the one device the user selected from the list.</summary>
internal static class Operations
{
    public static Func<List<UsbEntry>> ReadInventory = Inventory.Read;

    public static Dictionary<string, object?> Run(
        string action,
        BuildReport report,
        string? serial,
        string? connection,
        bool execute
    )
    {
        if (report.Model)
            throw new DeviceException("A CPU model ELF cannot be loaded on hardware");
        Dictionary<string, object?> device = Devices.Choose(
            Devices.Detect(report.Profile, null, ReadInventory()),
            serial,
            connection
        );
        string kind = (string)device["transport"]!;
        Dictionary<string, object?> result;
        switch (kind, action)
        {
            case ("usb-dfu", "flash"):
                result = Loading.ThroughUsbLoader(report, (string)device["serial"]!, execute);
                break;
            case ("usb-dfu", _):
                throw new DeviceException(
                    "The STM32 USB loader can only load an image; debugging needs the running firmware"
                );
            case ("serial", "flash"):
                result = Loading.ThroughRunningFirmware(report, Port(device), execute);
                break;
            case ("serial", "debug-plan"):
                result = DebugPlanOverSerial(report, Port(device), execute);
                break;
            case ("stlink-swd", "flash"):
                result = StLink.Load(report, device, execute);
                break;
            case ("stlink-swd", "debug-plan"):
                result = StLink.DebugPlan(report, device, DebugConfiguration(report), execute);
                break;
            case ("uf2" or "usb-agent", "flash"):
                result = Pico.Load(report, device, execute);
                break;
            case ("usb-agent", "debug-plan"):
                result = Pico.DebugPlan(report, device, DebugConfiguration(report), execute);
                break;
            case ("uf2", _):
                throw new DeviceException(
                    "The ROM loader can only load an image; debugging needs the running firmware"
                );
            case ("esp-usb-jtag" or "esp-rom-uart", "flash"):
                result = Esp.Load(report, device, execute);
                break;
            case ("esp-usb-jtag" or "esp-rom-uart", "debug-plan"):
                result = Esp.DebugPlan(report, device, DebugConfiguration(report));
                result["requiresExplicitExecution"] = !execute;
                break;
            case ("jlink-swd", "flash"):
                result = JLink.Load(report, device, execute);
                break;
            case ("jlink-swd", "debug-plan"):
                result = JLink.DebugPlan(report, device, DebugConfiguration(report), execute);
                break;
            default:
                throw new DeviceException($"The connection kind {kind} cannot be used for {action}");
        }
        result["device"] = device;
        result.TryAdd("commands", new List<object>());
        return result;
    }

    /// <summary>What every debug session of this build needs, whatever reaches the board.</summary>
    private static Dictionary<string, object?> DebugConfiguration(BuildReport report)
    {
        if (report.Json.GetProperty("configuration").GetString() != "Debug")
            throw new DeviceException("Build Debug firmware before debugging");
        string map = Path.ChangeExtension(report.Artifact, ".nilframework.json");
        if (!File.Exists(map))
            throw new DeviceException("The SDK backend did not produce a bound debug map");
        return new Dictionary<string, object?>
        {
            ["type"] = "nilframework",
            ["request"] = "launch",
            ["name"] = "NilFramework: " + report.Profile.Id,
            ["program"] = report.Artifact,
            ["debugMap"] = map,
            ["model"] = false,
            ["gdbPath"] = Tools.Find("gdb"),
        };
    }

    /// <summary>One read-only question to the selected device: is it the project's board or chip?</summary>
    public static Dictionary<string, object?> Verify(Dictionary<string, object?> device, Profile profile)
    {
        switch ((string)device["transport"]!)
        {
            case "stlink-swd":
                return StLink.Verify(device, profile);
            case "uf2":
                return Pico.Verify(device, profile);
            case "jlink-swd":
                return JLink.Verify(device, profile);
            case "usb-agent":
                return new Dictionary<string, object?>
                {
                    ["status"] = "agent-query-required",
                    ["reason"] = "Use debug-plan --execute with the Debug build report to check the running image",
                };
            case "esp-usb-jtag" or "esp-rom-uart":
                return new Dictionary<string, object?>
                {
                    ["status"] = "bootloader-required",
                    ["reason"] =
                        "The chip is checked by esptool during an explicit flash; detection never toggles reset",
                };
            case "serial":
                Identification found = Agent.Identify(Port(device));
                if (found.Status != "firmware")
                    return new Dictionary<string, object?> { ["status"] = "unverified", ["reason"] = found.Reason };
                JsonElement identity = found.Identity!.Value;
                string? Field(string name) =>
                    identity.TryGetProperty(name, out JsonElement value) ? value.ToString() : null;
                bool same =
                    Field("boardId") == profile.Id
                    && Field("revision") == profile.Json.GetProperty("revision").GetString()
                    && Field("profileHash") == CanonicalJson.Sha256(profile.Json)
                    && Field("runtimeAbi") == "5";
                return new Dictionary<string, object?>
                {
                    ["status"] = same ? "compatible" : "board-mismatch",
                    ["identity"] = identity,
                    ["exactBoardVerified"] = true,
                    ["evidence"] = "Identity reported by the running firmware",
                };
            default:
                return new Dictionary<string, object?> { ["status"] = "unsupported" };
        }
    }

    private static Dictionary<string, object?> DebugPlanOverSerial(BuildReport report, string port, bool execute)
    {
        Dictionary<string, object?> configuration = DebugConfiguration(report);
        configuration["usbPort"] = port;
        if (execute)
        {
            Identification found = Agent.Identify(port);
            bool same =
                found.Identity is JsonElement running
                && report.Identity is JsonElement expected
                && CanonicalJson.Bytes(running).AsSpan().SequenceEqual(CanonicalJson.Bytes(expected));
            if (!same)
                throw new DeviceException("The board does not run this build; load it first");
        }
        return new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "debug-plan",
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = !execute,
            ["debugConfiguration"] = configuration,
        };
    }

    public static string Port(Dictionary<string, object?> device)
    {
        var ports = (List<string>)device["ports"]!;
        if (ports.Count != 1)
            throw new DeviceException("The selected device has no single serial port");
        return ports[0];
    }
}
