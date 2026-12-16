using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>
/// nRF54L15 boards behind a SEGGER J-Link, driven with the vendor's command-line tools: a
/// read-only check of the chip, loading, and the GDB server a debug session connects to.
/// </summary>
internal static class JLink
{
    private const string Chip = "nRF54L15_M33";

    /// <summary>The part number the chip's factory information holds at 0x00FFC31C.</summary>
    private const uint PartNumber = 0x54b15;

    private static string Serial(Dictionary<string, object?> device)
    {
        string serial = (string)device["serial"]!;
        return Regex.IsMatch(serial, "^[0-9]{4,16}$")
            ? serial
            : throw new DeviceException("J-Link requires its numeric probe serial");
    }

    private static List<string> Commander(Dictionary<string, object?> device, string script)
    {
        string program = Tools.Find("jlink")
            ?? throw new DeviceException("SEGGER J-Link tools are missing; install the vendor package");
        return
        [
            program,
            "-device",
            Chip,
            "-if",
            "SWD",
            "-speed",
            "1000",
            "-SelectEmuBySN",
            Serial(device),
            "-NoGui",
            "1",
            "-ExitOnError",
            "1",
            "-CommandFile",
            script,
        ];
    }

    /// <summary>Read the chip's part number through the probe. Never writes Flash.</summary>
    public static Dictionary<string, object?> Verify(Dictionary<string, object?> device, Profile? profile)
    {
        if (profile is null || profile.Platform != "NRF54L15")
            return Status("profile-mismatch", "The project is not for an nRF54L15 board");
        List<string> command;
        try
        {
            string folder = Path.Combine(Sdk.CacheRoot, "operations", Serial(device));
            Directory.CreateDirectory(folder);
            string script = Path.Combine(folder, "identify.jlink");
            File.WriteAllText(script, "connect\nmem32 0x00ffc31c, 1\nmem32 0x00ffc328, 2\nexit\n");
            command = Commander(device, script);
        }
        catch (DeviceException error)
        {
            return Status("connection-failed", error.Message);
        }
        (int code, string output) = Processes.Run(command, 30);
        if (code < 0)
            return Status("connection-failed", output);
        Match part = Regex.Match(output, @"00FFC31C\s*=\s*([0-9A-Fa-f]{8})", RegexOptions.IgnoreCase);
        bool compatible =
            code == 0
            && part.Success
            && uint.Parse(part.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) == PartNumber;
        return new Dictionary<string, object?>
        {
            ["status"] = compatible ? "compatible" : "chip-mismatch",
            ["family"] = "nRF54L15",
            ["exactBoardVerified"] = false,
        };
    }

    /// <summary>Check the chip, then let J-Link Commander load the image and start it.</summary>
    public static Dictionary<string, object?> Load(BuildReport report, Dictionary<string, object?> device, bool execute)
    {
        if (report.Profile.Platform != "NRF54L15")
            throw new DeviceException("J-Link loading is available for nRF54L15 boards");
        string elf = report.Artifact,
            folder = Path.GetDirectoryName(report.Source ?? report.Artifact)!;
        if (elf.IndexOfAny(['"', '\r', '\n']) >= 0)
            throw new DeviceException("Unsupported J-Link image path");
        string script = Path.Combine(folder, "flash.jlink");
        List<string> command = Commander(device, script);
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
        Dictionary<string, object?> check = Verify(device, report.Profile);
        if ((string)check["status"]! != "compatible")
            throw new DeviceException("Target verification failed: " + JsonSerializer.Serialize(check));
        result["verification"] = check;
        if (report.Source is not null)
            BuildReport.Verified(report.Source);
        File.WriteAllText(script, "connect\nloadfile \"" + elf.Replace('\\', '/') + "\"\nr\ng\nexit\n");
        (int code, string output) = Processes.Run(command, 120);
        File.WriteAllText(Path.Combine(folder, "flash-0.log"), output);
        if (code != 0)
            throw new DeviceException("Flash failed; see flash-0.log beside the build report");
        result["executed"] = true;
        result["flashed"] = true;
        return result;
    }

    /// <summary>The debug configuration and the J-Link GDB server it needs; with execute, the chip is checked first.</summary>
    public static Dictionary<string, object?> DebugPlan(
        BuildReport report,
        Dictionary<string, object?> device,
        Dictionary<string, object?> configuration,
        bool execute
    )
    {
        string server = Tools.Find("jlink-server") ?? throw new DeviceException("SEGGER J-Link GDB server is missing");
        int port = Processes.FreePort();
        configuration["target"] = "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
        configuration["resetStrategy"] = "jlink";
        configuration["runToEntry"] = true;
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "debug-plan",
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = !execute,
            ["commands"] = new List<List<string>>
            {
                new()
                {
                    server,
                    "-device",
                    Chip,
                    "-if",
                    "SWD",
                    "-select",
                    "USB=" + Serial(device),
                    "-port",
                    port.ToString(CultureInfo.InvariantCulture),
                    "-localhostonly",
                    "1",
                    "-singlerun",
                },
            },
            ["debugConfiguration"] = configuration,
        };
        if (!execute)
            return result;
        Dictionary<string, object?> check = Verify(device, report.Profile);
        if ((string)check["status"]! != "compatible")
            throw new DeviceException("Target verification failed: " + JsonSerializer.Serialize(check));
        result["verification"] = check;
        return result;
    }

    private static Dictionary<string, object?> Status(string status, string reason) =>
        new() { ["status"] = status, ["reason"] = reason };
}
