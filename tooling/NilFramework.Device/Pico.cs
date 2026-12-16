using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>
/// RP2350 boards: loading a UF2 through the chip's ROM loader with picotool, selected by the
/// USB serial number, and debugging through the agent on the firmware's own USB serial port.
/// </summary>
internal static class Pico
{
    private const uint FlashBase = 0x10000000,
        FamilyArmSecure = 0xe48bff59;

    private static string Picotool()
    {
        string? folder = Tools.Find("picotool-dir");
        string program = Path.Combine(folder ?? "", OperatingSystem.IsWindows() ? "picotool.exe" : "picotool");
        return folder is not null && File.Exists(program)
            ? program
            : throw new DeviceException("Picotool is required to load an RP2350 board");
    }

    /// <summary>Every block must be a well-formed RP2350 Arm Secure block inside the board's Flash. Returns the file hash.</summary>
    public static string CheckedUf2(string path, uint flashBytes)
    {
        byte[] data = File.ReadAllBytes(path);
        if (data.Length == 0 || data.Length % 512 != 0)
            throw new DeviceException("Invalid UF2 length");
        int total = data.Length / 512;
        var seen = new HashSet<uint>();
        for (int index = 0; index < total; index++)
        {
            ReadOnlySpan<byte> block = data.AsSpan(index * 512, 512);
            uint Word(int offset, ReadOnlySpan<byte> from) => BinaryPrimitives.ReadUInt32LittleEndian(from[offset..]);
            uint flags = Word(8, block),
                address = Word(12, block),
                size = Word(16, block),
                number = Word(20, block),
                count = Word(24, block);
            if (
                Word(0, block) != 0x0a324655
                || Word(4, block) != 0x9e5d5157
                || Word(508, block) != 0x0ab16f30
                || (flags & 0x2000) == 0
                || Word(28, block) != FamilyArmSecure
            )
                throw new DeviceException("UF2 does not target RP2350 Arm Secure");
            if (
                size is 0 or > 476
                || count != total
                || number >= total
                || !seen.Add(number)
                || address < FlashBase
                || (ulong)address + size > (ulong)FlashBase + flashBytes
            )
                throw new DeviceException("Invalid UF2 block/flash bounds");
        }
        return Hashes.Hex(SHA256.HashData(data));
    }

    /// <summary>Ask the ROM loader of the selected device which chip package and Flash size it has. Read-only.</summary>
    public static Dictionary<string, object?> Verify(Dictionary<string, object?> device, Profile? profile)
    {
        if (profile is null || profile.Platform != "RP2354")
            return Status("profile-mismatch", "The project is not for an RP2350 board");
        var volumes = (List<Dictionary<string, object?>>)device["volumes"]!;
        List<string> roots = volumes
            .Select(volume => (string?)volume["root"] ?? "")
            .Where(root => Regex.IsMatch(root, @"^[A-Za-z]:\\$"))
            .ToList();
        if (roots.Count != 1)
            return Status("unverified", "One selected ROM UF2 volume is required");
        string program;
        try
        {
            program = Picotool();
        }
        catch (DeviceException)
        {
            return Status("unverified", "Picotool is required to verify physical RP2350 package and flash");
        }
        (int code, string text) = Processes.Run([program, "info", "-a", "--ser", (string)device["serial"]!], 30);
        if (code != 0)
            return Status("connection-failed", "Selected ROM device could not be queried");
        const RegexOptions lines = RegexOptions.Multiline | RegexOptions.IgnoreCase;
        Match chip = Regex.Match(text, @"^\s*type:\s*(RP2350)\s*$", lines),
            package = Regex.Match(text, @"^\s*package:\s*(QFN(?:60|80))\s*$", lines);
        Match size = Regex.Match(text, @"^\s*flash size:\s*(\d+)\s*([KM])(?:B)?\s*$", lines);
        uint flash = size.Success
            ? uint.Parse(size.Groups[1].Value)
                * (size.Groups[2].Value.ToUpperInvariant() == "K" ? 1024u : 1024u * 1024u)
            : 0;
        string? variant = profile.Json.GetProperty("hardware").TryGetProperty("package", out JsonElement value)
            ? value.GetString()
            : null;
        if (variant is not ("A" or "B"))
            return Status("profile-mismatch", "RP2350 package A or B must be specified");
        string expected = variant == "A" ? "QFN60" : "QFN80";
        if (
            !chip.Success
            || !package.Success
            || package.Groups[1].Value.ToUpperInvariant() != expected
            || flash != profile.FlashBytes
        )
            return Status("chip-mismatch", "Physical RP2350 package/flash differs from the selected profile");
        return new Dictionary<string, object?>
        {
            ["status"] = "compatible",
            ["family"] = "RP2350",
            ["package"] = expected,
            ["flashBytes"] = flash,
            ["evidence"] = "Serial-selected picotool ROM query",
            ["exactBoardVerified"] = false,
            ["root"] = roots[0],
        };
    }

    /// <summary>
    /// Load the build's UF2. A board in ROM loader mode is checked and written directly; a board
    /// running firmware is first restarted into the ROM loader and found again by its serial number.
    /// </summary>
    public static Dictionary<string, object?> Load(BuildReport report, Dictionary<string, object?> device, bool execute)
    {
        Profile profile = report.Profile;
        if (profile.Platform != "RP2354")
            throw new DeviceException("UF2 loading is for RP2350 boards");
        string uf2 =
            report.Json.TryGetProperty("uf2", out JsonElement file) && file.ValueKind == JsonValueKind.String
                ? file.GetString()!
                : "";
        if (!File.Exists(uf2))
            throw new DeviceException("This build has no UF2");
        string serial = (string)device["serial"]!;
        bool running = (string)device["transport"]! == "usb-agent";
        var commands = new List<List<string>>();
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "flash",
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = !execute,
            ["commands"] = commands,
            ["uf2"] = uf2,
            ["uf2Sha256"] = CheckedUf2(uf2, profile.FlashBytes),
            ["afterTransport"] = "usb-agent",
            ["writeReadbackVerified"] = false,
        };
        if (!execute)
            return result;
        string program = Picotool();
        string folder = Path.GetDirectoryName(report.Source ?? report.Artifact)!;
        Dictionary<string, object?> rom = device;
        if (running)
        {
            // Any RP2040/RP2350 device with a serial port looks alike in the device list, a debug
            // probe included. Only firmware that says it is this project's board is restarted.
            string port = Operations.Port(device);
            Identification before = Agent.Identify(port);
            string? board =
                before.Identity is JsonElement identity && identity.TryGetProperty("boardId", out JsonElement id)
                    ? id.GetString()
                    : null;
            if (before.Status != "firmware" || board != profile.Id)
                throw new DeviceException(
                    $"The device on {port} does not run NilFramework Debug firmware for {profile.Id}; nothing was changed. Start its ROM loader with the BOOTSEL button to load it."
                );
            result["previousIdentity"] = before.Identity;
            List<string> reboot = [program, "reboot", "-u", "--ser", serial, "-f"];
            commands.Add(reboot);
            (int left, string said) = Processes.Run(reboot, 30);
            if (left != 0)
                throw new DeviceException(
                    "RP2350 did not enter ROM boot mode: " + (said.Length > 1500 ? said[^1500..] : said)
                );
            Dictionary<string, object?>? found = null;
            for (int attempt = 0; attempt < 30 && found is null; attempt++)
            {
                Loading.Pause(500);
                found = Same(profile, serial, "uf2");
            }
            rom = found
                ?? throw new DeviceException("The selected device did not reappear in UF2 mode; no file was copied");
        }
        Dictionary<string, object?> check = Verify(rom, profile);
        if ((string)check["status"]! != "compatible")
            throw new DeviceException("Target verification failed: " + JsonSerializer.Serialize(check));
        result["verification"] = check;
        if (report.Source is not null)
            BuildReport.Verified(report.Source);
        CheckedUf2(uf2, (uint)check["flashBytes"]!);
        List<string> load = [program, "load", "--ser", serial, "-v", "-x", uf2];
        commands.Add(load);
        (int code, string output) = Processes.Run(load, 120);
        File.WriteAllText(Path.Combine(folder, "flash-picotool.log"), output);
        if (code != 0)
            throw new DeviceException(
                "Picotool load/readback verification failed; see flash-picotool.log beside the build report"
            );
        result["executed"] = true;
        result["flashed"] = true;
        result["writeReadbackVerified"] = true;

        // Debug firmware comes back as a USB serial device with the same serial number and says which build it is.
        if (report.Identity is JsonElement expected && report.Json.GetProperty("configuration").GetString() == "Debug")
        {
            Dictionary<string, object?>? back = null;
            for (int attempt = 0; attempt < 30 && back is null; attempt++)
            {
                Loading.Pause(500);
                back = Same(profile, serial, "usb-agent");
            }
            Identification after = new("silent", "", null, null);
            if (back is not null)
            {
                string port = Operations.Port(back);
                for (int attempt = 0; attempt < 10 && after.Status != "firmware"; attempt++)
                {
                    try
                    {
                        after = Agent.Identify(port);
                    }
                    catch (Exception error) when (error is DeviceException or IOException) { } // The port is not ready yet.
                    if (after.Status != "firmware")
                        Loading.Pause(500);
                }
            }
            bool verified =
                after.Identity is JsonElement now
                && CanonicalJson.Bytes(now).AsSpan().SequenceEqual(CanonicalJson.Bytes(expected));
            result["runningIdentity"] = after.Identity;
            result["runningBuildVerified"] = verified;
            if (after.Identity is not null && !verified)
                throw new DeviceException(
                    "The board restarted, but reports a different build than the one just written"
                );
        }
        return result;
    }

    /// <summary>The debug configuration for the agent on the firmware's USB serial port; with execute, the board must run this build.</summary>
    public static Dictionary<string, object?> DebugPlan(
        BuildReport report,
        Dictionary<string, object?> device,
        Dictionary<string, object?> configuration,
        bool execute
    )
    {
        string port = Operations.Port(device);
        configuration["usbPort"] = port;
        if (execute)
        {
            Identification found = Agent.Identify(port);
            if (found.Status != "firmware")
                throw new DeviceException("No Debug USB agent response; load a matching Debug image first");
            bool same =
                found.Identity is JsonElement running
                && report.Identity is JsonElement expected
                && CanonicalJson.Bytes(running).AsSpan().SequenceEqual(CanonicalJson.Bytes(expected));
            if (!same)
                throw new DeviceException(
                    "Running USB firmware differs from this build/profile; load the matching image"
                );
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

    /// <summary>The device with this serial number, once it shows up as the given connection kind.</summary>
    private static Dictionary<string, object?>? Same(Profile profile, string serial, string kind)
    {
        var rows =
            (List<Dictionary<string, object?>>)Devices.Detect(profile, null, Operations.ReadInventory())["devices"]!;
        List<Dictionary<string, object?>> exact = rows.Where(row =>
                (string)row["transport"]! == kind
                && (string)row["match"]! != "mismatch"
                && string.Equals((string)row["serial"]!, serial, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();
        return exact.Count == 1 ? exact[0] : null;
    }

    private static Dictionary<string, object?> Status(string status, string reason) =>
        new() { ["status"] = status, ["reason"] = reason };
}
