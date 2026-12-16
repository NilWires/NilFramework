using System.Text.Json;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>Where the SDK lives: its files are part of what makes a build current.</summary>
internal static class Sdk
{
    private static string? root;

    /// <summary>
    /// The SDK or repository root: NILFRAMEWORK_ROOT, else the nearest directory above this
    /// program, or above the current folder, that holds the toolchain lock.
    /// </summary>
    public static string Root
    {
        get
        {
            if (root is not null)
                return root;
            string? candidate = Environment.GetEnvironmentVariable("NILFRAMEWORK_ROOT");
            if (string.IsNullOrEmpty(candidate))
            {
                // An installed SDK holds this program; a program built outside a checkout is started from inside it.
                foreach (string start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
                {
                    for (
                        DirectoryInfo? folder = new(start);
                        folder is not null && string.IsNullOrEmpty(candidate);
                        folder = folder.Parent
                    )
                        if (File.Exists(Path.Combine(folder.FullName, "tooling", "toolchain-lock.json")))
                            candidate = folder.FullName;
                }
            }
            if (
                string.IsNullOrEmpty(candidate)
                || !File.Exists(Path.Combine(candidate, "tooling", "toolchain-lock.json"))
            )
                throw new DeviceException("The NilFramework SDK root was not found; set NILFRAMEWORK_ROOT");
            return root = RealPath(candidate);
        }
        set => root = value is null ? null : RealPath(value);
    }

    public static string CacheRoot
    {
        get
        {
            string? cache = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
            if (!string.IsNullOrEmpty(cache))
                return cache;
            string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            return Path.Combine(
                string.IsNullOrEmpty(local)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache")
                    : local,
                "NilFramework"
            );
        }
    }

    /// <summary>
    /// The path with the spelling the file system stores. The root is hashed into the SDK
    /// identity as text, so "d:\x" and "D:\X" must not produce two identities.
    /// </summary>
    public static string RealPath(string path)
    {
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? parent = Path.GetDirectoryName(full);
        if (parent is null)
            return OperatingSystem.IsWindows() ? full.ToUpperInvariant() + Path.DirectorySeparatorChar : full;
        string name = Path.GetFileName(full);
        string real = Directory.Exists(parent)
            ? Directory.EnumerateFileSystemEntries(parent, name).Select(Path.GetFileName).FirstOrDefault() ?? name
            : name;
        return Path.Combine(RealPath(parent), real!);
    }

    /// <summary>Hash over the SDK files a build depends on; a build made by another SDK state is stale.</summary>
    public static string Identity()
    {
        string rootPath = Root;
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string manifest = Path.Combine(rootPath, "sdk-manifest.json");
        if (File.Exists(manifest))
        {
            using JsonDocument data = JsonDocument.Parse(File.ReadAllBytes(manifest));
            files["sdk-manifest.json"] = Hashes.File(manifest);
            foreach (JsonProperty entry in data.RootElement.GetProperty("files").EnumerateObject())
            {
                string path = Path.GetFullPath(Path.Combine(rootPath, entry.Name));
                if (
                    !path.StartsWith(rootPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(path)
                )
                    throw new DeviceException("SDK inputs are missing or unsafe; build is stale");
                files[entry.Name] = Hashes.File(path);
            }
        }
        else
        {
            // A development tree has no manifest: every file of the folders a build reads counts.
            string[] excluded = ["obj", ".git", "__pycache__"];
            foreach (
                string folder in new[]
                {
                    "framework",
                    "runtime",
                    "platforms",
                    "sdk",
                    "tooling",
                    Path.Combine("compiler", "NilFramework.Compiler", "bin", "Release", "net10.0"),
                }
            )
            {
                string start = Path.Combine(rootPath, folder);
                if (!Directory.Exists(start))
                    continue;
                foreach (string file in Directory.EnumerateFiles(start, "*", SearchOption.AllDirectories))
                {
                    string relative = Path.GetRelativePath(rootPath, file);
                    if (relative.Split(Path.DirectorySeparatorChar).Any(part => excluded.Contains(part)))
                        continue;
                    files[relative] = Hashes.File(file);
                }
            }
        }
        return CanonicalJson.Sha256(new Dictionary<string, object> { ["root"] = rootPath, ["files"] = files });
    }
}

/// <summary>A device profile the project is locked to, as stored in the immutable profile cache.</summary>
internal sealed class Profile(JsonElement json)
{
    public JsonElement Json { get; } = json;
    public string Id => Json.GetProperty("id").GetString()!;
    public string Platform => Json.GetProperty("platform").GetString()!;
    public string Chip => Json.GetProperty("chip").GetString()!;
    public uint FlashBytes => Json.GetProperty("memory").GetProperty("flashBytes").GetUInt32();
    public string? Family =>
        Json.GetProperty("hardware").TryGetProperty("family", out JsonElement family) ? family.GetString() : null;

    public string Revision => Json.GetProperty("revision").GetString()!;

    /// <summary>The profile a project lock names, checked against the locked hash.</summary>
    public static Profile Resolve(JsonElement projectLock)
    {
        string[] keys = projectLock.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
        if (
            !keys.SequenceEqual(["format", "profile", "registry", "runtimeAbi"])
            || projectLock.GetProperty("format").GetInt32() != 1
            || projectLock.GetProperty("runtimeAbi").GetInt32() != 5
        )
            throw new DeviceException("Invalid project device lock");
        JsonElement reference = projectLock.GetProperty("profile");
        string digest = reference.GetProperty("sha256").GetString() ?? "";
        if (!Regex.IsMatch(digest, "^[0-9a-f]{64}$"))
            throw new DeviceException("Invalid locked hash");
        string file = Path.Combine(Sdk.CacheRoot, "profiles", digest, "profile.json");
        if (!File.Exists(file))
            Restore(projectLock, reference);
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
        JsonElement profile = document.RootElement.Clone();
        ProfileCheck.Check(profile);
        if (
            CanonicalJson.Sha256(profile) != digest
            || new[] { "id", "version", "revision" }.Any(key =>
                profile.GetProperty(key).GetString() != reference.GetProperty(key).GetString()
            )
        )
            throw new DeviceException("Locked profile cache/identity mismatch");
        return new Profile(profile);
    }

    /// <summary>Put the locked profile back into the cache from the registry the lock names.</summary>
    private static void Restore(JsonElement projectLock, JsonElement reference)
    {
        JsonElement registry = projectLock.GetProperty("registry");
        string? kind =
            registry.ValueKind == JsonValueKind.Object && registry.TryGetProperty("kind", out JsonElement value)
                ? value.GetString()
                : null;
        string id = reference.GetProperty("id").GetString()!,
            version = reference.GetProperty("version").GetString()!,
            revision = reference.GetProperty("revision").GetString()!;
        Dictionary<string, object?> restored;
        if (kind == "builtin")
            restored = Registry.Pin(Registry.Select(id, version, revision));
        else if (kind == "git")
        {
            (string source, Dictionary<string, object?> pinned) = Registry.Fetch(
                registry.GetProperty("url").GetString()!,
                registry.GetProperty("commit").GetString()!
            );
            restored = Registry.Pin(Registry.Select(id, version, revision, source), pinned);
        }
        else
            throw new DeviceException("Unsupported profile registry");
        if (!CanonicalJson.Bytes(restored["profile"]).AsSpan().SequenceEqual(CanonicalJson.Bytes(reference)))
            throw new DeviceException("Pinned registry does not contain the locked profile hash");
    }
}

/// <summary>A device build that is proven current: same SDK, same project sources, same profile, untouched image.</summary>
internal sealed class BuildReport
{
    public required JsonElement Json { get; init; }
    public required Profile Profile { get; init; }

    /// <summary>The report file this was read from, so it can be checked again right before Flash is written.</summary>
    public string? Source { get; init; }
    public string Artifact => Json.GetProperty("artifact").GetString()!;
    public bool Model => Json.GetProperty("model").GetBoolean();
    public JsonElement? Identity =>
        Json.TryGetProperty("identity", out JsonElement identity) && identity.ValueKind == JsonValueKind.Object
            ? identity
            : null;
    public bool BehindBooter =>
        Json.TryGetProperty("backendReport", out JsonElement backend)
        && backend.ValueKind == JsonValueKind.Object
        && backend.TryGetProperty("bootloader", out JsonElement booter)
        && booter.ValueKind == JsonValueKind.Object;

    public static BuildReport Verified(string file)
    {
        JsonElement report;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
            report = document.RootElement.Clone();
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            throw new DeviceException("The build report cannot be read: " + error.Message);
        }
        if (!Is(report, "format", 1) || !Text(report, "result", "pass") || !Is(report, "runtimeAbi", 5))
            throw new DeviceException("A successful current device build is required");
        string project = Sdk.RealPath(report.GetProperty("project").GetString()!);
        if (Path.GetExtension(project) != ".csproj" || !File.Exists(project))
            throw new DeviceException("Select a NilFramework .csproj");
        using JsonDocument lockDocument = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(project)!, "nilframework.device.json"))
        );
        Profile profile = Profile.Resolve(lockDocument.RootElement);
        if (
            !report.TryGetProperty("dependencyInputs", out JsonElement dependencies)
            || dependencies.ValueKind != JsonValueKind.Object
            || !Text(report, "sdkIdentity", Sdk.Identity())
            || !Unchanged(dependencies)
        )
            throw new DeviceException("Build is stale; SDK or backend inputs changed");
        if (
            !CanonicalJson
                .Bytes(lockDocument.RootElement)
                .AsSpan()
                .SequenceEqual(CanonicalJson.Bytes(report.GetProperty("profileLock")))
            || !Text(report, "profileHash", CanonicalJson.Sha256(profile.Json))
            || !CanonicalJson
                .Bytes(SourceInputs(project))
                .AsSpan()
                .SequenceEqual(CanonicalJson.Bytes(report.GetProperty("sourceInputs")))
        )
            throw new DeviceException("Build is stale; rebuild the selected project/profile");
        string artifact = report.GetProperty("artifact").GetString()!;
        if (
            !File.Exists(artifact)
            || !File.ReadAllBytes(artifact).AsSpan().StartsWith("\u007fELF"u8)
            || !Text(report, "artifactSha256", Hashes.File(artifact))
        )
            throw new DeviceException("Build artifact hash mismatch");
        if (
            !report.TryGetProperty("assets", out JsonElement assets)
            || assets.ValueKind != JsonValueKind.Object
            || !assets.EnumerateObject().Any()
        )
            throw new DeviceException("Build has no pinned load assets; rebuild with the current SDK");
        if (!Unchanged(assets))
            throw new DeviceException("Load/debug asset was modified; rebuild");
        return new BuildReport
        {
            Json = report,
            Profile = profile,
            Source = Path.GetFullPath(file),
        };
    }

    private static bool Is(JsonElement value, string name, int expected) =>
        value.TryGetProperty(name, out JsonElement found)
        && found.ValueKind == JsonValueKind.Number
        && found.GetInt32() == expected;

    private static bool Text(JsonElement value, string name, string expected) =>
        value.TryGetProperty(name, out JsonElement found)
        && found.ValueKind == JsonValueKind.String
        && found.GetString() == expected;

    private static bool Unchanged(JsonElement files) =>
        files
            .EnumerateObject()
            .All(entry => File.Exists(entry.Name) && Hashes.File(entry.Name) == entry.Value.GetString());

    /// <summary>Hashes of the project's own files and of the build settings files above it.</summary>
    internal static SortedDictionary<string, string> SourceInputs(string project)
    {
        string folder = Path.GetDirectoryName(project)!;
        string[] skippedFolders = ["bin", "obj", ".git", "__pycache__", ".vs", ".vscode", ".idea"];
        string[] skippedSuffixes = [".user", ".suo", ".log", ".swp", ".swo", ".tmp"];
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(folder, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => skippedFolders.Contains(part)))
                continue;
            if (skippedSuffixes.Contains(Path.GetExtension(file).ToLowerInvariant()) || file.EndsWith('~'))
                continue;
            files[relative] = Hashes.File(file);
        }
        for (string? parent = Path.GetDirectoryName(folder); parent is not null; parent = Path.GetDirectoryName(parent))
            foreach (
                string name in new[]
                {
                    "Directory.Build.props",
                    "Directory.Build.targets",
                    "Directory.Packages.props",
                    "global.json",
                    "NuGet.Config",
                    "nuget.config",
                }
            )
            {
                string path = Path.Combine(parent, name);
                if (File.Exists(path))
                    files["@parent/" + path] = Hashes.File(path);
            }
        return files;
    }
}
