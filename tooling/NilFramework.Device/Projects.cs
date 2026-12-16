using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>
/// Board registries: the one that ships with the SDK, a folder, or a pinned commit of a Git
/// repository. Every profile is validated as data and must match the hash its index pins.
/// </summary>
internal static partial class Registry
{
    private static readonly HashSet<string> DeviceNames =
    [
        "con",
        "prn",
        "aux",
        "nul",
        .. Enumerable.Range(1, 9).Select(i => "com" + i),
        .. Enumerable.Range(1, 9).Select(i => "lpt" + i),
    ];

    /// <summary>The registry that ships with the SDK.</summary>
    public static string Builtin => Path.Combine(Sdk.Root, "boards", "registry");

    /// <summary>Replaceable in tests: run git and return its exit code, raw output and error text.</summary>
    public static Func<IReadOnlyList<string>, (int Code, byte[] Output, string Error)> Git = command =>
    {
        var start = new System.Diagnostics.ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in command)
            start.ArgumentList.Add(argument);
        // Never wait for a person: a registry that needs credentials is refused, not prompted for.
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "Never";
        try
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)
                ?? throw new System.ComponentModel.Win32Exception();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            using var output = new MemoryStream();
            process.StandardOutput.BaseStream.CopyTo(output);
            process.WaitForExit();
            return (process.ExitCode, output.ToArray(), errors.Result);
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            return (-1, [], "git could not be started: " + error.Message);
        }
    };

    private static JsonElement Index(string source)
    {
        string file = Path.Combine(source, "index.json");
        if (!File.Exists(file))
            throw new DeviceException("Invalid registry index");
        JsonElement index;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
            index = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new DeviceException("Invalid registry index");
        }
        if (
            index.ValueKind != JsonValueKind.Object
            || !index.TryGetProperty("format", out JsonElement format)
            || format.ValueKind != JsonValueKind.Number
            || format.GetRawText() != "1"
            || !index.TryGetProperty("profiles", out JsonElement rows)
            || rows.ValueKind != JsonValueKind.Array
        )
            throw new DeviceException("Invalid registry index");
        var seen = new HashSet<(string?, string?, string?)>();
        foreach (JsonElement row in rows.EnumerateArray())
        {
            if (
                Text(row, "id") is null
                || Text(row, "version") is null
                || Text(row, "revision") is null
                || !Version.TryParse(Text(row, "version"), out _)
                || !seen.Add((Text(row, "id"), Text(row, "version"), Text(row, "revision")))
                || !Sha().IsMatch(Text(row, "sha256") ?? "")
            )
                throw new DeviceException("Duplicate or invalid registry entry");
            ProfileFile(source, Text(row, "path"));
        }
        return index;
    }

    /// <summary>Accept portable registry names and reject Windows drive and device aliases.</summary>
    private static string ProfileFile(string source, string? name)
    {
        if (
            name is null
            || !SafePath().IsMatch(name)
            || name.Split('/').Any(part => part.EndsWith('.') || DeviceNames.Contains(part.Split('.')[0]))
        )
            throw new DeviceException("Unsafe profile path");
        string root = Path.GetFullPath(source),
            target = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
        return target.StartsWith(
            root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase
        )
            ? target
            : throw new DeviceException("Unsafe profile path");
    }

    private static Version Semantic(JsonElement row) => Version.Parse(Text(row, "version")!);

    private static List<JsonElement> Latest(List<JsonElement> rows)
    {
        if (rows.Count == 0)
            return rows;
        Version latest = rows.Max(Semantic)!;
        return rows.Where(row => Semantic(row) == latest).ToList();
    }

    /// <summary>One profile: validated as data, and checked against the hash and identity its index row pins.</summary>
    public static Profile Select(string board, string? version = null, string? revision = null, string? source = null)
    {
        source ??= Builtin;
        List<JsonElement> rows = Index(source)
            .GetProperty("profiles")
            .EnumerateArray()
            .Where(row =>
                Text(row, "id") == board
                && (string.IsNullOrEmpty(version) || Text(row, "version") == version)
                && (string.IsNullOrEmpty(revision) || Text(row, "revision") == revision)
            )
            .ToList();
        if (string.IsNullOrEmpty(version))
            rows = Latest(rows);
        if (rows.Count != 1)
            throw new DeviceException("Choose an exact board/version/revision from the registry");
        string file = ProfileFile(source, Text(rows[0], "path"));
        if (!File.Exists(file))
            throw new DeviceException("The registry names a profile file it does not contain");
        byte[] raw = File.ReadAllBytes(file);
        if (raw.Length > 1024 * 1024)
            throw new DeviceException("Oversized profile");
        JsonElement profile;
        try
        {
            using JsonDocument document = JsonDocument.Parse(raw);
            profile = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new DeviceException("The profile is not valid JSON");
        }
        ProfileCheck.Check(profile);
        if (
            CanonicalJson.Sha256(profile) != Text(rows[0], "sha256")
            || new[] { "id", "version", "revision" }.Any(key => Text(profile, key) != Text(rows[0], key))
        )
            throw new DeviceException("Profile hash/identity mismatch");
        return new Profile(profile);
    }

    /// <summary>The newest version of every board offered for new projects, with what a board picker shows.</summary>
    public static List<Dictionary<string, object?>> Selectable(string? source = null)
    {
        source ??= Builtin;
        JsonElement index = Index(source);
        List<JsonElement> all = index.GetProperty("profiles").EnumerateArray().ToList();
        // A registry that does not say which boards it offers is limited to the boards the SDK offers.
        JsonElement list = index.TryGetProperty("selectable", out JsonElement own)
            ? own
            : Index(Builtin).GetProperty("selectable");
        if (
            list.ValueKind != JsonValueKind.Array
            || list.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.String)
        )
            throw new DeviceException("Invalid selectable board list");
        List<string> allowed = list.EnumerateArray().Select(value => value.GetString()!).ToList();
        if (allowed.Distinct().Count() != allowed.Count)
            throw new DeviceException("Invalid selectable board list");
        var result = new List<Dictionary<string, object?>>();
        foreach (string board in allowed)
        {
            foreach (JsonElement row in Latest(all.Where(candidate => Text(candidate, "id") == board).ToList()))
            {
                Profile profile = Select(board, Text(row, "version"), Text(row, "revision"), source);
                var entry = row.EnumerateObject()
                    .ToDictionary(property => property.Name, property => (object?)property.Value);
                entry["platform"] = profile.Platform;
                entry["chip"] = profile.Chip;
                entry["connections"] = profile.Json.GetProperty("connections");
                result.Add(entry);
            }
        }
        return result;
    }

    /// <summary>Put the profile into the immutable cache and return the lock a project keeps.</summary>
    public static Dictionary<string, object?> Pin(Profile profile, Dictionary<string, object?>? registry = null)
    {
        string digest = CanonicalJson.Sha256(profile.Json),
            folder = Path.Combine(Sdk.CacheRoot, "profiles", digest),
            file = Path.Combine(folder, "profile.json");
        byte[] canonical = CanonicalJson.Bytes(profile.Json);
        Directory.CreateDirectory(folder);
        if (File.Exists(file) && !File.ReadAllBytes(file).AsSpan().SequenceEqual(canonical))
            throw new DeviceException("Immutable profile cache has been modified");
        if (!File.Exists(file))
            File.WriteAllBytes(file, canonical);
        return new Dictionary<string, object?>
        {
            ["format"] = 1,
            ["profile"] = new Dictionary<string, object?>
            {
                ["id"] = profile.Id,
                ["version"] = Text(profile.Json, "version"),
                ["revision"] = profile.Revision,
                ["sha256"] = digest,
            },
            ["registry"] = registry ?? new Dictionary<string, object?> { ["kind"] = "builtin" },
            ["runtimeAbi"] = 5,
        };
    }

    /// <summary>
    /// Bring one commit of a registry kept in a Git repository into the cache. Only its index and
    /// the profile files the index names are taken, each is validated, and their hashes are
    /// recorded so that a later change of the cached copy is noticed.
    /// </summary>
    public static (string Source, Dictionary<string, object?> Registry) Fetch(string url, string commit)
    {
        if (!RegistryUrl().IsMatch(url) || url.Contains("..", StringComparison.Ordinal))
            throw new DeviceException("Registry must use an HTTPS Git URL without credentials");
        if (!Commit().IsMatch(commit))
            throw new DeviceException("Pin a full Git commit; branches are not reproducible");
        string folder = Path.Combine(
            Sdk.CacheRoot,
            "registries",
            Hashes.Hex(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(url + "@" + commit)))
        );
        string repository = Path.Combine(folder, "git"),
            data = Path.Combine(folder, "data"),
            marker = Path.Combine(folder, "verified.json");
        var registry = new Dictionary<string, object?>
        {
            ["kind"] = "git",
            ["url"] = url,
            ["commit"] = commit,
        };
        void ValidateAll()
        {
            foreach (JsonElement row in Index(data).GetProperty("profiles").EnumerateArray())
                Select(Text(row, "id")!, Text(row, "version"), Text(row, "revision"), data);
        }
        if (File.Exists(marker))
        {
            using JsonDocument state = JsonDocument.Parse(File.ReadAllBytes(marker));
            if (Text(state.RootElement, "url") != url || Text(state.RootElement, "commit") != commit)
                throw new DeviceException("Registry cache identity mismatch");
            foreach (JsonProperty entry in state.RootElement.GetProperty("files").EnumerateObject())
            {
                string file = ProfileFile(data, entry.Name);
                if (!File.Exists(file) || Hashes.File(file) != entry.Value.GetString())
                    throw new DeviceException("Registry cache was modified");
            }
            ValidateAll();
            return (data, registry);
        }
        byte[] Run(string what, params string[] arguments)
        {
            (int code, byte[] output, string error) = Git(arguments);
            return code == 0
                ? output
                : throw new DeviceException(what + " failed: " + (error.Length > 1200 ? error[^1200..] : error).Trim());
        }
        if (!Directory.Exists(repository))
        {
            Directory.CreateDirectory(repository);
            Run("Preparing the registry cache", "init", "--bare", repository);
        }
        Run("Fetching the registry", "-C", repository, "fetch", "--depth=1", "--no-tags", url, commit);
        // A monorepo publishes its data-only catalog from a fixed subtree. Legacy
        // standalone registries retain their root layout and existing lock identity.
        (int rootIndex, _, _) = Git(["-C", repository, "cat-file", "-e", commit + ":index.json"]);
        string prefix = rootIndex == 0 ? "" : "boards/registry/";
        byte[] Blob(string name)
        {
            byte[] content = Run(
                "Reading " + name + " from the registry",
                "-C",
                repository,
                "show",
                commit + ":" + prefix + name
            );
            return content.Length > 1024 * 1024 ? throw new DeviceException("Registry data too large") : content;
        }
        Directory.CreateDirectory(data);
        File.WriteAllBytes(Path.Combine(data, "index.json"), Blob("index.json"));
        List<JsonElement> rows = Index(data).GetProperty("profiles").EnumerateArray().ToList();
        if (rows.Count > 512)
            throw new DeviceException("Registry too large");
        foreach (JsonElement row in rows)
        {
            string file = ProfileFile(data, Text(row, "path"));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, Blob(Text(row, "path")!));
            Select(Text(row, "id")!, Text(row, "version"), Text(row, "revision"), data);
        }
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories))
            files[Path.GetRelativePath(data, file).Replace('\\', '/')] = Hashes.File(file);
        File.WriteAllBytes(
            marker,
            CanonicalJson.Bytes(
                new Dictionary<string, object?>
                {
                    ["url"] = url,
                    ["commit"] = commit,
                    ["files"] = files,
                }
            )
        );
        return (data, registry);
    }

    private static string? Text(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object
        && value.TryGetProperty(name, out JsonElement found)
        && found.ValueKind == JsonValueKind.String
            ? found.GetString()
            : null;

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha();

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex Commit();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9._-]*(/[a-z0-9][a-z0-9._-]*)*\.json$")]
    private static partial Regex SafePath();

    [GeneratedRegex(@"^https://[A-Za-z0-9.-]+/[A-Za-z0-9_./-]+(?:\.git)?$")]
    private static partial Regex RegistryUrl();
}

/// <summary>Creating a device project: a .csproj locked to one board profile.</summary>
internal static partial class NewProject
{
    public static Dictionary<string, object?> Create(
        string destination,
        string name,
        string board,
        string? version,
        string? revision,
        string? source = null,
        Dictionary<string, object?>? registry = null
    )
    {
        destination = Path.GetFullPath(destination);
        if (!Identifier().IsMatch(name))
            throw new DeviceException("Project name must be an identifier");
        string root = Sdk.Root;
        bool inside = (destination + Path.DirectorySeparatorChar).StartsWith(
            root + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase
        );
        if (inside || (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any()))
            throw new DeviceException("Create the project in a new folder outside the SDK");
        Profile profile = Registry.Select(board, version, revision, source);
        Dictionary<string, object?> deviceLock = Registry.Pin(profile, registry);
        Directory.CreateDirectory(destination);
        string At(string file) => Path.Combine(destination, file);
        var utf8 = new UTF8Encoding(false);
        // Source and project files get the line endings of the computer they are created on.
        void Write(string file, string text) =>
            File.WriteAllText(At(file), text.Replace("\n", Environment.NewLine), utf8);
        File.WriteAllBytes(At("nilframework.device.json"), CanonicalJson.Bytes(Json(deviceLock)));
        File.WriteAllBytes(
            At("nilframework.project.json"),
            CanonicalJson.Bytes(
                Json(new Dictionary<string, object?> { ["format"] = 1, ["project"] = name + ".csproj" })
            )
        );

        bool stm32 = profile.Platform == "STM32";
        var values = new List<(string Name, string Value)>
        {
            ("TargetFramework", "net10.0"),
            ("Nullable", "enable"),
            ("DebugType", "portable"),
            ("NoWarn", "0436"),
            ("NilFrameworkPlatform", profile.Platform),
            ("NilFrameworkEntryPoint", name + ".Program.Main"),
            ("NilFrameworkOutputName", name),
            ("NilFrameworkExpectedResult", "42"),
            ("NilFrameworkStressGc", "false"),
            ("NilFrameworkParkOnInfiniteSleep", "true"),
            // Collections and tasks are in every new project: only what a program uses reaches the firmware.
            ("NilFrameworkCollections", "true"),
            ("NilFrameworkTasks", "true"),
            ("NilFrameworkNativeCallbacks", "true"),
            ("NilFrameworkHeapBytes", stm32 ? "8192" : "16384"),
            ("NilFrameworkStackBytes", stm32 ? "8192" : "16384"),
        };
        if (profile.Platform == "ESP32")
            values.Add(("NilFrameworkEspTarget", "esp32c6"));
        var project = new StringBuilder(
            "<?xml version='1.0' encoding='utf-8'?>\n<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n"
        );
        foreach ((string property, string value) in values)
            project.Append($"    <{property}>{SecurityElement.Escape(value)}</{property}>\n");
        const string debugOnly =
            "    <NilFrameworkUsbDebug Condition=\"'$(Configuration)' == 'Debug'\">true</NilFrameworkUsbDebug>\n";
        if (profile.Platform == "RP2354")
            project.Append("    <NilFrameworkUsbDiagnostics>true</NilFrameworkUsbDiagnostics>\n").Append(debugOnly);
        // Debug firmware carries the cooperative debug agent on the console UART or the chip's USB port (the property name predates UART transports).
        if (stm32 && Stm32Agent.Transport(profile.Id, profile.Family) is not null)
            project.Append(debugOnly);
        project
            .Append(
                "  </PropertyGroup>\n  <Import Project=\"$(NilFrameworkRoot)/framework/compatibility/nanoframework/NilFramework.nanoFramework.props\" />\n"
            )
            .Append("  <Import Project=\"$(NilFrameworkRoot)/sdk/NilFramework.Native.targets\" />\n</Project>");
        Write(name + ".csproj", project.ToString());
        // Machine-local output paths must be imported before Microsoft.NET.Sdk props.
        Write(
            "Directory.Build.props",
            "<Project><Import Project=\"nilframework.local.props\" Condition=\"Exists('nilframework.local.props')\" /></Project>\n"
        );
        Write(
            "nilframework.local.props",
            "<?xml version='1.0' encoding='utf-8'?>\n<Project><PropertyGroup><NilFrameworkRoot>"
                + SecurityElement.Escape(root)
                + "</NilFrameworkRoot></PropertyGroup></Project>"
        );
        Write(".gitignore", "bin/\nobj/\nnilframework.local.props\n");
        Write("GlobalUsings.cs", "global using NilFramework.Hardware;\n");
        Write(
            "Program.cs",
            "namespace "
                + name
                + ";\npublic static class Program {\n    private sealed class Cell { public int Value; }\n    public static int Main() {\n"
                + "        var cell = new Cell { Value = 42 };\n        System.GC.Collect();\n        return cell.Value;\n    }\n}\n"
        );
        return new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["project"] = At(name + ".csproj"),
            ["deviceLock"] = deviceLock,
        };
    }

    private static JsonElement Json(object value)
    {
        using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(value));
        return document.RootElement.Clone();
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();
}

/// <summary>The connector map of a board: what is on every header pin and which pins this project's build uses.</summary>
internal static partial class Pinout
{
    public static Dictionary<string, object?> Report(Profile profile)
    {
        Profile mapped = profile;
        if (!profile.Json.TryGetProperty("pinout", out _))
        {
            // An older lock of this board predates its map; the current profile's map applies when the hardware is the same.
            if (profile.Id == "nucleo-g491re")
            {
                Profile candidate = Registry.Select(profile.Id);
                if (
                    candidate.Revision == profile.Revision
                    && Same(candidate.Json.GetProperty("hardware"), profile.Json.GetProperty("hardware"))
                    && Same(candidate.Json.GetProperty("memory"), profile.Json.GetProperty("memory"))
                )
                    mapped = candidate;
            }
            if (!mapped.Json.TryGetProperty("pinout", out _))
                throw new DeviceException(
                    "This pinned profile has no compatible connector map. The project lock was not changed."
                );
        }
        JsonElement map = mapped.Json.GetProperty("pinout"),
            hardware = profile.Json.GetProperty("hardware");
        JsonElement notes = map.GetProperty("notes");
        var roles = new Dictionary<string, List<string>>();
        void Role(string? pin, string name)
        {
            if (pin is not null)
            {
                if (!roles.TryGetValue(pin, out List<string>? list))
                    roles[pin] = list = [];
                list.Add(name);
            }
        }
        if (hardware.TryGetProperty("gpio", out JsonElement gpio))
            foreach (JsonElement pin in gpio.EnumerateArray())
                Role(pin.GetString(), "GPIO");
        foreach (
            (string bus, string[] names) in new[]
            {
                ("spi", new[] { "SCK", "MOSI", "MISO" }),
                ("i2c", ["SDA", "SCL"]),
                ("uart", ["TX", "RX"]),
            }
        )
        {
            if (
                !hardware.TryGetProperty(bus, out JsonElement entry)
                || !entry.TryGetProperty("pins", out JsonElement pins)
            )
                continue;
            int index = 0;
            foreach (JsonElement pin in pins.EnumerateArray())
            {
                if (index < names.Length)
                    Role(pin.GetString(), bus.ToUpperInvariant() + " " + names[index]);
                index++;
            }
        }
        foreach (string bus in new[] { "adc", "pwm" })
            if (hardware.TryGetProperty(bus, out JsonElement entry))
                Role(entry.GetProperty("pin").GetString(), bus.ToUpperInvariant());
        HashSet<string?> reservedPins = hardware.TryGetProperty("reserved", out JsonElement reservedList)
            ? reservedList.EnumerateArray().Select(pin => pin.GetString()).ToHashSet()
            : [];

        var headers = new List<Dictionary<string, object?>>();
        foreach (JsonElement header in map.GetProperty("headers").EnumerateArray())
        {
            List<string> signals = header
                .GetProperty("signals")
                .EnumerateArray()
                .Select(signal => signal.GetString()!)
                .ToList();
            List<string> labels = header.TryGetProperty("labels", out JsonElement given)
                ? given.EnumerateArray().Select(label => label.GetString()!).ToList()
                : signals;
            var pins = new List<Dictionary<string, object?>>();
            for (int index = 0; index < signals.Count; index++)
            {
                string signal = signals[index];
                List<string> mcu = signal.Split('/').Where(pin => McuPin().IsMatch(pin)).ToList();
                List<string> remarks = new[] { signal }
                    .Concat(mcu)
                    .Where(key => notes.TryGetProperty(key, out _))
                    .Select(key => notes.GetProperty(key).GetString()!)
                    .ToList();
                if (signal.Contains('/'))
                    remarks.Add(
                        notes.TryGetProperty("alternatives", out JsonElement alternatives)
                            ? alternatives.GetString()!
                            : "Routing depends on solder bridges."
                    );
                List<string> reserved = mcu.Where(pin => reservedPins.Contains(pin)).ToList();
                if (reserved.Count > 0)
                    remarks.Add("Reserved by this build profile: " + string.Join(", ", reserved));
                pins.Add(
                    new Dictionary<string, object?>
                    {
                        ["number"] = index + 1,
                        ["label"] = labels[index],
                        ["signal"] = signal,
                        ["kind"] =
                            mcu.Count > 0 ? "mcu"
                            : signal is "GND" or "AGND" ? "ground"
                            : signal == "NC" ? "nc"
                            : signal == "NRST" ? "reset"
                            : signal == "BOOT0" ? "boot"
                            : signal is "IOREF" or "VREFP" ? "reference"
                            : "power",
                        ["mcuPins"] = mcu,
                        ["logicalPins"] = mcu.Select(pin => (pin[1] - 'A') * 16 + int.Parse(pin[2..])).ToList(),
                        ["roles"] = mcu.SelectMany(pin => roles.GetValueOrDefault(pin, []))
                            .Distinct()
                            .Order(StringComparer.Ordinal)
                            .ToList(),
                        ["reserved"] = reserved,
                        ["notes"] = remarks.Distinct().ToList(),
                    }
                );
            }
            var row = header
                .EnumerateObject()
                .Where(property => property.Name is not ("signals" or "labels"))
                .ToDictionary(property => property.Name, property => (object?)property.Value);
            row["pins"] = pins;
            headers.Add(row);
        }
        // Other header positions that carry the same MCU pin.
        foreach (Dictionary<string, object?> header in headers)
        foreach (Dictionary<string, object?> pin in (List<Dictionary<string, object?>>)header["pins"]!)
            pin["aliases"] = (
                from other in headers
                from candidate in (List<Dictionary<string, object?>>)other["pins"]!
                where
                    (Id(other), (int)candidate["number"]!) != (Id(header), (int)pin["number"]!)
                    && ((List<string>)pin["mcuPins"]!).Intersect((List<string>)candidate["mcuPins"]!).Any()
                select $"{candidate["label"]} ({Id(other)}-{candidate["number"]})"
            ).ToList();
        return new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["board"] = profile.Id,
            ["version"] = profile.Json.GetProperty("version").GetString(),
            ["revision"] = profile.Revision,
            ["profileSha256"] = CanonicalJson.Sha256(profile.Json),
            ["hardwareAccessed"] = false,
            ["mapProfileVersion"] = mapped.Json.GetProperty("version").GetString(),
            ["mapProfileSha256"] = CanonicalJson.Sha256(mapped.Json),
            ["boardRevision"] = map.GetProperty("boardRevision"),
            ["orientation"] = map.GetProperty("orientation"),
            ["sources"] = map.GetProperty("sources"),
            ["headers"] = headers,
        };
    }

    private static string Id(Dictionary<string, object?> header) => ((JsonElement)header["id"]!).GetString()!;

    private static bool Same(JsonElement left, JsonElement right) =>
        CanonicalJson.Bytes(left).AsSpan().SequenceEqual(CanonicalJson.Bytes(right));

    [GeneratedRegex("^P[A-K](?:[0-9]|1[0-5])$")]
    private static partial Regex McuPin();
}
