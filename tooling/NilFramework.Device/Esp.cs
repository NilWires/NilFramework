using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>
/// ESP32-C6 boards: loading with esptool from the ESP-IDF Python environment over the chip's
/// USB serial/JTAG port or a USB-UART bridge, and the ESP-IDF OpenOCD server for debugging.
/// </summary>
internal static class Esp
{
    private static string Tool(string name, string message) => Tools.Find(name) ?? throw new DeviceException(message);

    /// <summary>The build's Flash files with their offsets, checked to lie inside the build folder and the board's Flash without overlap.</summary>
    public static List<(string Offset, string File)> FlashFiles(BuildReport report)
    {
        string firmware = Path.GetFullPath(
            Path.Combine(report.Json.GetProperty("backendOutput").GetString()!, "firmware")
        );
        using JsonDocument arguments = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(firmware, "flasher_args.json"))
        );
        var files = new List<(string, string)>();
        var regions = new List<(long Start, long End)>();
        foreach (JsonProperty entry in arguments.RootElement.GetProperty("flash_files").EnumerateObject())
        {
            string file = Path.GetFullPath(Path.Combine(firmware, entry.Value.GetString()!));
            bool hex = entry.Name.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            if (
                !long.TryParse(
                    hex ? entry.Name[2..] : entry.Name,
                    hex ? NumberStyles.HexNumber : NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out long start
                )
                || !file.StartsWith(firmware + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || !File.Exists(file)
            )
                throw new DeviceException("Invalid ESP flash layout");
            long end = start + new FileInfo(file).Length;
            if (end > report.Profile.FlashBytes || regions.Any(region => start < region.End && end > region.Start))
                throw new DeviceException("Invalid ESP flash layout");
            regions.Add((start, end));
            files.Add((entry.Name, file));
        }
        if (files.Count == 0)
            throw new DeviceException("Invalid ESP flash layout");
        return files;
    }

    /// <summary>
    /// Ask the chip for its Flash size, then write. esptool refuses another chip type by itself
    /// and compares a checksum of every written region with the file.
    /// </summary>
    public static Dictionary<string, object?> Load(BuildReport report, Dictionary<string, object?> device, bool execute)
    {
        Profile profile = report.Profile;
        if (profile.Chip != "esp32c6")
            throw new DeviceException("ESP loading is available for ESP32-C6 boards");
        string python = Tool("idf-python", "ESP32-C6 IDF tools are required");
        string port = Operations.Port(device);
        List<(string Offset, string File)> files = FlashFiles(report);
        List<string> common = [python, "-m", "esptool", "--chip", "esp32c6", "--port", port];
        List<string> ask = [.. common, "--after", "no-reset", "flash-id"],
            write = [.. common, "write-flash", .. files.SelectMany(file => new[] { file.Offset, file.File })];
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "flash",
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = !execute,
            ["commands"] = new List<List<string>> { ask, write },
            ["writeReadbackVerified"] = false,
        };
        if (!execute)
            return result;
        string folder = Path.GetDirectoryName(report.Source ?? report.Artifact)!;
        if (report.Source is not null)
            BuildReport.Verified(report.Source);
        (int code, string output) = Processes.Run(ask, 60);
        if (code != 0 && (string)device["transport"]! == "esp-usb-jtag" && Server(device, 0) is List<string> server)
        {
            // A debug server that ended without resuming leaves the CPU halted, and a halted chip
            // does not serve its USB serial port. Explicit loading authorizes one reset through JTAG.
            List<string> release =
            [
                .. server.TakeWhile(part => part != "bindto 127.0.0.1").SkipLast(1),
                "-c",
                "gdb_port disabled",
                "-c",
                "tcl_port disabled",
                "-c",
                "telnet_port disabled",
                "-c",
                "init",
                "-c",
                "reset run",
                "-c",
                "shutdown",
            ];
            (int released, string log) = Processes.Run(release, 30);
            File.WriteAllText(Path.Combine(folder, "esp-reset-connect.log"), log);
            result["resetConnection"] = new Dictionary<string, object?>
            {
                ["resetRequested"] = true,
                ["released"] = released == 0,
                ["commands"] = new List<List<string>> { release },
            };
            Loading.Pause(2000);
            (code, output) = Processes.Run(ask, 60);
        }
        File.WriteAllText(Path.Combine(folder, "flash-0.log"), output);
        if (code != 0)
            throw new DeviceException(
                "The ESP32-C6 did not answer on "
                    + port
                    + "; nothing was written. Press the RESET button on the board and try again; see flash-0.log beside the build report."
            );
        Match size = Regex.Match(output, @"Detected flash size:\s*(\d+)\s*MB", RegexOptions.IgnoreCase);
        if (
            !size.Success
            || long.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) * 1024 * 1024 < profile.FlashBytes
        )
            throw new DeviceException("ESP flash capacity differs from the selected profile; no images were written");
        result["flashMegabytes"] = int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture);
        (code, output) = Processes.Run(write, 180);
        File.WriteAllText(Path.Combine(folder, "flash-1.log"), output);
        if (code != 0)
            throw new DeviceException("Flash failed; see flash-1.log beside the build report");
        result["executed"] = true;
        result["flashed"] = true;
        if ((string)device["transport"]! == "esp-usb-jtag")
        {
            // The chip restarts after loading and its USB port leaves the bus for a moment. A debug
            // server that attaches in that moment cannot examine the chip, so wait until it is back.
            string serial = (string)device["serial"]!;
            bool back = false;
            Loading.Pause(1500);
            for (int attempt = 0; attempt < 30 && !back; attempt++)
            {
                back = Operations
                    .ReadInventory()
                    .Any(usb =>
                        string.Equals(usb.Serial, serial, StringComparison.OrdinalIgnoreCase) && usb.Ports.Count > 0
                    );
                Loading.Pause(back ? 1500 : 500);
            }
            result["deviceBack"] = back;
        }
        // One confirmation per file; anything less means esptool did not compare a region.
        result["writeReadbackVerified"] =
            Regex.Matches(output, "Hash of data verified", RegexOptions.IgnoreCase).Count >= files.Count;
        return result;
    }

    /// <summary>The debug configuration and the ESP-IDF OpenOCD server for the chip's built-in JTAG.</summary>
    public static Dictionary<string, object?> DebugPlan(
        BuildReport report,
        Dictionary<string, object?> device,
        Dictionary<string, object?> configuration
    )
    {
        if ((string)device["transport"]! != "esp-usb-jtag")
            throw new DeviceException("This connection has no source debugger; use the chip's own USB port");
        string tools = Tool("idf-tools", "ESP-IDF tools are missing");
        string? gdb = Tools.Find("riscv-gdb") ?? Newest(tools, "riscv32-esp-elf-gdb", "riscv32-esp-elf-gdb.exe");
        int port = Processes.FreePort();
        List<string> server = Server(device, port) ?? throw new DeviceException("ESP-IDF OpenOCD is missing");
        configuration["gdbPath"] = gdb
            ?? throw new DeviceException("Install ESP-IDF RISC-V GDB before debugging ESP32-C6");
        configuration["target"] = "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
        configuration["resetStrategy"] = "openocd";
        configuration["runToEntry"] = true;
        return new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "debug-plan",
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = true,
            ["commands"] = new List<List<string>> { server },
            ["debugConfiguration"] = configuration,
        };
    }

    /// <summary>The ESP-IDF OpenOCD server for the chip's built-in JTAG, or null when OpenOCD is not installed.</summary>
    private static List<string>? Server(Dictionary<string, object?> device, int port)
    {
        string? tools = Tools.Find("idf-tools");
        string? program = tools is null ? null : Newest(tools, "openocd-esp32", "openocd.exe");
        if (program is null)
            return null;
        string serial = (string)device["serial"]!;
        if (!Regex.IsMatch(serial, "^[A-Za-z0-9:._-]{4,96}$"))
            throw new DeviceException("Unsupported device serial number");
        return
        [
            // The debug adapter follows one thread; without this the server lists FreeRTOS tasks and numbers them differently.
            program,
            "-s",
            Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(program)!)!, "share", "openocd", "scripts"),
            "-c",
            "set ESP_RTOS none",
            "-f",
            "board/esp32c6-builtin.cfg",
            "-c",
            "adapter serial {" + serial + "}",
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
    }

    /// <summary>The newest installed version of a tool under the ESP-IDF tools folder.</summary>
    private static string? Newest(string tools, string package, string file)
    {
        string folder = Path.Combine(tools, package);
        return Directory.Exists(folder)
            ? Directory
                .EnumerateFiles(folder, file, SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
                .LastOrDefault()
            : null;
    }
}
