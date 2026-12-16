using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>Running a program outside this tool; replaceable in tests.</summary>
internal static class Processes
{
    /// <summary>Exit code and combined output. A program that cannot start or does not finish in time gives -1.</summary>
    public static Func<IReadOnlyList<string>, int, (int Code, string Output)> Run = (command, seconds) =>
    {
        var start = new ProcessStartInfo(command[0])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in command.Skip(1))
            start.ArgumentList.Add(argument);
        try
        {
            using Process process = Process.Start(start) ?? throw new Win32Exception();
            Task<string> output = process.StandardOutput.ReadToEndAsync(),
                errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(seconds * 1000))
            {
                process.Kill(entireProcessTree: true);
                return (-1, $"{Path.GetFileName(command[0])} did not finish within {seconds} s");
            }
            return (process.ExitCode, output.Result + errors.Result);
        }
        catch (Win32Exception error)
        {
            return (-1, error.Message);
        }
    };

    public static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }
}

/// <summary>
/// An ST-LINK probe driven through OpenOCD: a read-only check of the chip behind it, loading
/// with readback, and the server a debug session connects to.
/// </summary>
internal static partial class StLink
{
    private static readonly Dictionary<string, string> Targets = new()
    {
        ["G0"] = "stm32g0x",
        ["G4"] = "stm32g4x",
        ["H7"] = "stm32h7x",
        ["F4"] = "stm32f4x",
    };
    private static readonly uint[] IdAddresses = [0xe0042000, 0x40015800, 0x5c001000],
        FlashSizeAddresses = [0x1fff75e0, 0x1fff7a22, 0x1ff1e880];
    private static readonly string[] NoServers =
    [
        "-c",
        "gdb_port disabled",
        "-c",
        "tcl_port disabled",
        "-c",
        "telnet_port disabled",
    ];

    private static string OpenOcd() => Tools.Find("openocd") ?? throw new DeviceException("OpenOCD is missing");

    private static string Target(Profile profile) =>
        profile.Family is string family && Targets.TryGetValue(family, out string? target)
            ? target
            : throw new DeviceException("ST-LINK loading is not available for this chip family");

    private static string Serial(Dictionary<string, object?> device)
    {
        string serial = (string)device["serial"]!;
        return ProbeSerial().IsMatch(serial) ? serial : throw new DeviceException("Invalid ST-LINK serial");
    }

    /// <summary>A path as a Tcl word.</summary>
    private static string Tcl(string value)
    {
        value = value.Replace('\\', '/');
        if (value.IndexOfAny(['{', '}', '\r', '\n']) >= 0)
            throw new DeviceException("Unsupported Tcl path/identifier");
        return "{" + value + "}";
    }

    /// <summary>OpenOCD with its script folder, the selected probe and the chip family's target script.</summary>
    private static List<string> Start(Dictionary<string, object?> device, Profile profile, params string[] before)
    {
        string program = OpenOcd();
        return
        [
            program,
            "-s",
            Path.Combine(Path.GetDirectoryName(program)!, "scripts"),
            "-f",
            "interface/stlink.cfg",
            "-c",
            "adapter serial " + Serial(device),
            "-f",
            "target/" + Target(profile) + ".cfg",
            .. before,
        ];
    }

    public static List<string> LoadCommand(Dictionary<string, object?> device, Profile profile, string elf) =>
        [.. Start(device, profile), .. NoServers, "-c", "program " + Tcl(elf) + " verify reset exit"];

    /// <summary>A sleeping target may gate SWD until reset is asserted.</summary>
    public static List<string> WakeCommand(Dictionary<string, object?> device, Profile profile) =>
        [
            .. Start(device, profile, "-c", "reset_config srst_only srst_nogate connect_assert_srst"),
            .. NoServers,
            "-c",
            "init",
            "-c",
            "reset halt",
            "-c",
            "shutdown",
        ];

    public static List<string> ServerCommand(Dictionary<string, object?> device, Profile profile, int port) =>
        [
            .. Start(device, profile),
            "-c",
            "bindto 127.0.0.1",
            "-c",
            "gdb_port " + port.ToString(CultureInfo.InvariantCulture),
            "-c",
            "tcl_port disabled",
            "-c",
            "telnet_port disabled",
            "-c",
            "init",
            "-c",
            "halt",
        ];

    /// <summary>Commands that read the chip's identification registers without reset, halt or target script.</summary>
    public static List<string> ProbeCommands(string serial, uint idAddress, uint flashSizeAddress)
    {
        if (!ProbeSerial().IsMatch(serial))
            throw new DeviceException("Invalid ST-LINK serial");
        if (!IdAddresses.Contains(idAddress) || !FlashSizeAddresses.Contains(flashSizeAddress))
            throw new DeviceException("Unsupported MCU identification registers");
        return
        [
            "gdb_port disabled",
            "tcl_port disabled",
            "telnet_port disabled",
            "source [find interface/stlink.cfg]",
            "adapter serial " + serial,
            "transport select dapdirect_swd",
            "adapter speed 1000",
            "reset_config none",
            "swd newdap nil_id cpu",
            "dap create nil_id.dap -chain-position nil_id.cpu",
            "target create nil_id.cpu cortex_m -dap nil_id.dap -endian little",
            "nil_id.cpu configure -work-area-size 0",
            "init",
            $"echo NIL_IDCODE=[lindex [nil_id.cpu read_memory 0x{idAddress:x} 32 1] 0]",
            $"echo NIL_FLASH_KIB=[lindex [nil_id.cpu read_memory 0x{flashSizeAddress:x} 16 1] 0]",
            "echo NIL_CPUID=[lindex [nil_id.cpu read_memory 0xe000ed00 32 1] 0]",
            "echo NIL_STATE=[nil_id.cpu curstate]",
            "shutdown",
        ];
    }

    /// <summary>
    /// Compare the chip behind the probe with the one the board is declared to carry: device ID,
    /// Flash size and CPU core. Never writes Flash, resets or halts.
    /// </summary>
    public static Dictionary<string, object?> Verify(Dictionary<string, object?> device, Profile? profile)
    {
        if ((string?)device.GetValueOrDefault("profileMatch") == "mismatch")
            return Status("profile-mismatch", "USB board label differs from expected profile");
        using JsonDocument catalog = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(Sdk.Root, "boards", "discovery.json"))
        );
        List<JsonElement> boards = catalog.RootElement.GetProperty("boards").EnumerateArray().ToList();
        string? boardId = (string?)device.GetValueOrDefault("boardId");
        bool external =
            profile is not null
            && profile
                .Json.GetProperty("connections")
                .EnumerateArray()
                .Any(c =>
                    c.GetProperty("kind").GetString() == "stlink-swd"
                    && c.TryGetProperty("externalProbe", out JsonElement value)
                    && value.ValueKind == JsonValueKind.True
                );
        // A probe that names no board, or is not part of one, is checked against the project's chip.
        JsonElement board =
            profile is not null && (boardId is null || external)
                ? boards.FirstOrDefault(b => b.GetProperty("chip").GetString() == "STM32" + profile.Chip)
                : boards.FirstOrDefault(b => b.GetProperty("id").GetString() == boardId);
        if (board.ValueKind != JsonValueKind.Object || !board.TryGetProperty("verification", out JsonElement expected))
            return Status("unsupported", "No qualified MCU identification recipe for this board");
        string? program = Tools.Find("openocd");
        if (program is null)
            return Status("tool-missing", "OpenOCD is missing");
        uint Number(string name, uint otherwise) =>
            expected.TryGetProperty(name, out JsonElement value) ? value.GetUInt32() : otherwise;
        var command = new List<string> { program };
        string scripts = Path.Combine(Path.GetDirectoryName(program)!, "scripts");
        if (Directory.Exists(scripts))
        {
            command.Add("-s");
            command.Add(scripts);
        }
        foreach (
            string step in ProbeCommands(
                (string)device["serial"]!,
                Number("idAddress", 0xe0042000),
                Number("flashAddress", 0x1fff75e0)
            )
        )
        {
            command.Add("-c");
            command.Add(step);
        }
        (int code, string output) = Processes.Run(command, 25);
        if (code != 0)
            return Status("connection-failed", output.Length > 4000 ? output[^4000..] : output);
        var values = new Dictionary<string, uint>();
        foreach (string key in new[] { "IDCODE", "FLASH_KIB", "CPUID" })
        {
            Match match = Regex.Match(output, "^NIL_" + key + @"=(0x[0-9a-fA-F]+|[0-9]+)\s*$", RegexOptions.Multiline);
            if (!match.Success)
                return Status("invalid-response", "Missing " + key);
            string text = match.Groups[1].Value;
            values[key] = text.StartsWith("0x", StringComparison.Ordinal)
                ? Convert.ToUInt32(text[2..], 16)
                : uint.Parse(text, CultureInfo.InvariantCulture);
        }
        uint deviceId = values["IDCODE"] & 0xfff;
        bool compatible =
            deviceId == Number("deviceId", 0)
            && values["FLASH_KIB"] == Number("flashKiB", 0)
            && ((values["CPUID"] >> 4) & 0xfff) == Number("cpuPart", 0xc24);
        Match state = Regex.Match(output, @"^NIL_STATE=(\w+)\s*$", RegexOptions.Multiline);
        return new Dictionary<string, object?>
        {
            ["status"] = compatible ? "compatible" : "chip-mismatch",
            ["deviceId"] = "0x" + deviceId.ToString("x"),
            ["revisionId"] = "0x" + (values["IDCODE"] >> 16).ToString("x"),
            ["flashKiB"] = values["FLASH_KIB"],
            ["cpuid"] = "0x" + values["CPUID"].ToString("x"),
            ["family"] = expected.GetProperty("family").GetString(),
            ["targetState"] = state.Success ? state.Groups[1].Value : "unknown",
            ["exactPartAndPackageVerified"] = false,
            ["flashWritten"] = false,
            ["resetRequested"] = false,
            ["haltRequested"] = false,
        };
    }

    /// <summary>
    /// Check the chip, then load with OpenOCD's own readback. Explicit loading authorizes one
    /// reset when the target does not answer; the chip is checked again after it.
    /// </summary>
    public static Dictionary<string, object?> Load(BuildReport report, Dictionary<string, object?> device, bool execute)
    {
        // The bootloader starts only the image it recorded a checksum for; a probe would bypass that record.
        if (report.BehindBooter)
            throw new DeviceException(
                "This build is linked behind the NilFramework bootloader, which starts only what was loaded through it; load it over the serial port (--connection serial), or rebuild without NilFrameworkBootloader"
            );
        List<string> command = LoadCommand(device, report.Profile, report.Artifact);
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "flash",
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = !execute,
            ["commands"] = new List<List<string>> { command },
            ["writeReadbackVerified"] = false,
        };
        if (!execute)
            return result;
        string folder = Path.GetDirectoryName(report.Source ?? report.Artifact)!;
        Dictionary<string, object?> check = Verify(device, report.Profile);
        if ((string)check["status"]! == "connection-failed")
        {
            List<string> wake = WakeCommand(device, report.Profile);
            (int woke, string log) = Processes.Run(wake, 30);
            File.WriteAllText(Path.Combine(folder, "stlink-reset-connect.log"), log);
            if (woke != 0)
                throw new DeviceException("ST-LINK reset connection failed; no firmware was written");
            result["resetConnection"] = new Dictionary<string, object?>
            {
                ["resetRequested"] = true,
                ["haltRequested"] = true,
                ["commands"] = new List<List<string>> { wake },
                ["reason"] = check,
            };
            // A successful reset says nothing about which chip it is: check it again.
            check = Verify(device, report.Profile);
        }
        RequireCompatible(check);
        result["verification"] = check;
        if (report.Source is not null)
            BuildReport.Verified(report.Source);
        (int code, string output) = Processes.Run(command, 120);
        File.WriteAllText(Path.Combine(folder, "flash-0.log"), output);
        if (code != 0)
            throw new DeviceException("Flash failed; see flash-0.log beside the build report");
        result["executed"] = true;
        result["flashed"] = true;
        result["writeReadbackVerified"] = true;
        return result;
    }

    /// <summary>The debug configuration and the OpenOCD server it needs; with execute, the chip is checked first.</summary>
    public static Dictionary<string, object?> DebugPlan(
        BuildReport report,
        Dictionary<string, object?> device,
        Dictionary<string, object?> configuration,
        bool execute
    )
    {
        int port = Processes.FreePort();
        configuration["target"] = "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
        configuration["resetStrategy"] = "openocd";
        configuration["runToEntry"] = true;
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "debug-plan",
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = !execute,
            ["commands"] = new List<List<string>> { ServerCommand(device, report.Profile, port) },
            ["debugConfiguration"] = configuration,
        };
        if (!execute)
            return result;
        Dictionary<string, object?> check = Verify(device, report.Profile);
        RequireCompatible(check);
        result["verification"] = check;
        return result;
    }

    private static void RequireCompatible(Dictionary<string, object?> check)
    {
        if ((string)check["status"]! != "compatible")
            throw new DeviceException("Target verification failed: " + JsonSerializer.Serialize(check));
    }

    private static Dictionary<string, object?> Status(string status, string reason) =>
        new() { ["status"] = status, ["reason"] = reason };

    [GeneratedRegex("^[0-9a-fA-F]{8,64}$")]
    private static partial Regex ProbeSerial();
}
