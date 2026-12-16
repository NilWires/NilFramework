using System.Text.Json;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>A project the device commands work for: its .csproj and the board profile it is locked to.</summary>
internal static class Project
{
    public static (string File, Profile Profile) Load(string path)
    {
        string full = Path.GetFullPath(path);
        if (Directory.Exists(full))
        {
            using JsonDocument settings = JsonDocument.Parse(
                File.ReadAllBytes(Path.Combine(full, "nilframework.project.json"))
            );
            string name = settings.RootElement.GetProperty("project").GetString() ?? "";
            if (Path.GetFileName(name) != name || name.Contains('\\'))
                throw new DeviceException("Project descriptor must name a sibling .csproj");
            full = Path.Combine(full, name);
        }
        if (Path.GetExtension(full) != ".csproj" || !File.Exists(full))
            throw new DeviceException("Select a NilFramework .csproj");
        string lockFile = Path.Combine(Path.GetDirectoryName(full)!, "nilframework.device.json");
        if (!File.Exists(lockFile))
            throw new DeviceException("The project has no device lock (nilframework.device.json)");
        using JsonDocument projectLock = JsonDocument.Parse(File.ReadAllBytes(lockFile));
        return (full, Profile.Resolve(projectLock.RootElement));
    }
}

/// <summary>
/// The list of connected devices a project can use. Passive: it is built from what the
/// operating system reports, and no device is contacted.
/// </summary>
internal static partial class Devices
{
    private static readonly HashSet<(string, string)> UsbUartBridges =
    [
        ("10c4", "ea60"),
        ("1a86", "7523"),
        ("1a86", "55d4"),
        ("0403", "6001"),
        ("0403", "6010"),
        ("0403", "6014"),
    ];
    private static readonly HashSet<string> BootVolumeLabels = ["RP2350", "RPI-RP2", "RP2350_ARM_S"];

    /// <summary>Chips whose Debug firmware answers identity queries and can restart into a loader.</summary>
    public static bool SerialCapable(Profile? profile) =>
        profile is not null
        && profile.Platform == "STM32"
        && Stm32Agent.Transport(profile.Id, profile.Family) is not null;

    public static Dictionary<string, object?> Detect(Profile? profile, string? serial, List<UsbEntry> inventory)
    {
        List<Dictionary<string, object?>> rows = Probes(inventory, profile?.Id);
        foreach (Dictionary<string, object?> row in rows)
        {
            row["id"] = $"{row["transport"]}:{row["serial"]}";
            row["match"] = (string?)row["profileMatch"] == "mismatch" ? "mismatch" : "candidate";
        }
        foreach (UsbEntry usb in inventory)
        {
            string vid = usb.Vid.ToLowerInvariant(),
                pid = usb.Pid.ToLowerInvariant();
            string? kind = null;
            if (vid == "1366")
                kind = "jlink-swd";
            // The STM32 system loader, started by the BOOT button; it reports no chip type.
            else if ((vid, pid) == ("0483", "df11"))
                kind = "usb-dfu";
            else if (vid == "303a")
                kind = "esp-usb-jtag";
            else if (UsbUartBridges.Contains((vid, pid)) && usb.Ports.Count > 0)
                kind = "esp-rom-uart";
            else if (vid == "2e8a")
                kind =
                    usb.Volumes.Any(v => BootVolumeLabels.Contains(v.Label.ToUpperInvariant())) ? "uf2"
                    : usb.Ports.Count > 0 ? "usb-agent"
                    : null;
            // A board that identifies itself needs no connection kind in its profile: any other
            // USB serial port is offered, and asked who it is only when the user acts.
            if (SerialCapable(profile) && usb.Ports.Count == 1 && kind is null or "esp-rom-uart")
                kind = "serial";
            if (kind is null || !SafeSerial().IsMatch(usb.Serial))
                continue;
            rows.Add(
                new Dictionary<string, object?>
                {
                    ["id"] = kind + ":" + usb.Serial,
                    ["serial"] = usb.Serial,
                    ["transport"] = kind,
                    ["ports"] = usb.Ports,
                    ["volumes"] = usb
                        .Volumes.Select(v => new Dictionary<string, object?> { ["root"] = v.Root, ["label"] = v.Label })
                        .ToList(),
                    ["boardId"] = null,
                    ["match"] = "candidate",
                    ["mcuVerification"] = new Dictionary<string, object?> { ["status"] = "not-checked" },
                }
            );
        }
        foreach (Dictionary<string, object?> row in rows)
            if ((string)row["transport"]! is "esp-rom-uart" or "jlink-swd" or "serial")
                row["requiresExplicitSelection"] = true;
        if (profile is not null)
        {
            List<JsonElement> connections = profile.Json.GetProperty("connections").EnumerateArray().ToList();
            HashSet<string?> allowed = connections.Select(c => c.GetProperty("kind").GetString()).ToHashSet();
            foreach (Dictionary<string, object?> row in rows)
            {
                string transport = (string)row["transport"]!;
                row["targetProfileId"] = profile.Id;
                // A probe that is not part of the board cannot say which board it is wired to.
                if (
                    connections.Any(c =>
                        c.GetProperty("kind").GetString() == transport
                        && c.TryGetProperty("externalProbe", out JsonElement external)
                        && external.ValueKind == JsonValueKind.True
                    )
                )
                {
                    row["match"] = "candidate";
                    row["profileMatch"] = "unknown";
                }
                bool offeredWithoutProfileEntry =
                    (transport == "serial" && SerialCapable(profile))
                    || (transport == "usb-dfu" && profile.Platform == "STM32");
                if (!allowed.Contains(transport) && !offeredWithoutProfileEntry)
                    row["match"] = "mismatch";
            }
        }
        if (serial is not null)
            rows = rows.Where(row =>
                    string.Equals((string)row["serial"]!, serial, StringComparison.OrdinalIgnoreCase)
                    || (string)row["id"]! == serial
                )
                .ToList();
        List<Dictionary<string, object?>> usable = rows.Where(row => (string)row["match"]! != "mismatch").ToList();
        // Kinds that must be chosen by name (a serial port, a USB-UART bridge) never count as a second candidate.
        List<Dictionary<string, object?>> unprompted = usable
            .Where(row => !row.ContainsKey("requiresExplicitSelection"))
            .ToList();
        string? automatic = unprompted.Count == 1 ? (string?)unprompted[0]["id"] : null;
        return new Dictionary<string, object?>
        {
            ["format"] = 1,
            ["result"] = "pass",
            ["devices"] = rows,
            ["automaticCandidate"] = automatic,
            ["passive"] = true,
        };
    }

    /// <summary>ST-LINK probes; a Nucleo board is recognized by the label of the probe's drive.</summary>
    private static List<Dictionary<string, object?>> Probes(List<UsbEntry> inventory, string? expectedBoard)
    {
        using JsonDocument catalog = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(Sdk.Root, "boards", "discovery.json"))
        );
        JsonElement probe = catalog.RootElement.GetProperty("stlink");
        string vendor = probe.GetProperty("vid").GetString()!;
        HashSet<string?> products = probe.GetProperty("pids").EnumerateArray().Select(p => p.GetString()).ToHashSet();
        var result = new List<Dictionary<string, object?>>();
        foreach (UsbEntry usb in inventory)
        {
            if (
                usb.Vid.ToLowerInvariant() != vendor
                || !products.Contains(usb.Pid.ToLowerInvariant())
                || !ProbeSerial().IsMatch(usb.Serial)
            )
                continue;
            SortedSet<string> labels = new(usb.Volumes.Select(v => v.Label.ToUpperInvariant()), StringComparer.Ordinal);
            List<JsonElement> matches = catalog
                .RootElement.GetProperty("boards")
                .EnumerateArray()
                .Where(board =>
                    board.GetProperty("labels").EnumerateArray().Any(label => labels.Contains(label.GetString()!))
                )
                .ToList();
            JsonElement? board = matches.Count == 1 ? matches[0] : null;
            string? boardId = board?.GetProperty("id").GetString();
            result.Add(
                new Dictionary<string, object?>
                {
                    ["transport"] = "stlink-swd",
                    ["serial"] = usb.Serial,
                    ["usb"] = new Dictionary<string, object?> { ["vid"] = usb.Vid, ["pid"] = usb.Pid },
                    ["ports"] = usb.Ports,
                    ["volumeLabels"] = labels.ToList(),
                    ["boardId"] = boardId,
                    ["chip"] = board?.GetProperty("chip").GetString(),
                    ["boardEvidence"] = board is null ? "unknown" : "volume-label",
                    ["mcuVerification"] = new Dictionary<string, object?> { ["status"] = "not-checked" },
                    ["profileMatch"] =
                        expectedBoard is not null && boardId is not null
                            ? (expectedBoard == boardId ? "label-match" : "mismatch")
                            : "unknown",
                }
            );
        }
        return result;
    }

    /// <summary>The one device an operation is for.</summary>
    public static Dictionary<string, object?> Choose(
        Dictionary<string, object?> report,
        string? serial,
        string? connection
    )
    {
        var devices = ((List<Dictionary<string, object?>>)report["devices"]!)
            .Where(d =>
                (string)d["match"]! != "mismatch"
                && (connection is null || (string)d["transport"]! == connection)
                && (
                    serial is null
                    || string.Equals((string)d["serial"]!, serial, StringComparison.OrdinalIgnoreCase)
                    || (string)d["id"]! == serial
                )
            )
            .ToList();
        // A probe and its serial port are one USB device, and a board may be connected by two
        // cables; without an explicit connection, kinds that must be chosen by name step back.
        if (devices.Count > 1 && connection is null)
        {
            var probes = devices.Where(d => !d.ContainsKey("requiresExplicitSelection")).ToList();
            if (probes.Count > 0)
                devices = probes;
        }
        if (devices.Count != 1)
            throw new DeviceException("Expected exactly one matching device; select a serial explicitly");
        return devices[0];
    }

    [GeneratedRegex("^[A-Za-z0-9&_.:-]{4,96}$")]
    private static partial Regex SafeSerial();

    [GeneratedRegex("^[0-9a-fA-F]{8,64}$")]
    private static partial Regex ProbeSerial();
}
