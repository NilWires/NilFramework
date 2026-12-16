using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>
/// Installing the build tools a project is missing into the NilFramework cache. Every download
/// is pinned by hash in the SDK's lock files and every source tree by a full commit. PATH,
/// drivers and vendor license agreements are never touched.
/// </summary>
internal static partial class Prepare
{
    /// <summary>Replaceable in tests: copy what an HTTPS address returns into a stream.</summary>
    public static Action<string, Stream> Fetch = (url, output) =>
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(60) };
        using HttpResponseMessage response = client
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead)
            .GetAwaiter()
            .GetResult();
        if (!response.IsSuccessStatusCode)
            throw new DeviceException($"Download failed ({(int)response.StatusCode}): {url}");
        using Stream body = response.Content.ReadAsStream();
        byte[] buffer = new byte[1024 * 1024];
        long total = 0;
        for (int count; (count = body.Read(buffer, 0, buffer.Length)) > 0; )
        {
            if ((total += count) > 4L * 1024 * 1024 * 1024)
                throw new DeviceException("Tool archive exceeds download budget");
            output.Write(buffer, 0, count);
        }
    };

    /// <summary>Replaceable in tests: run a program (git, python, tar) with extra environment; exit code and combined output.</summary>
    public static Func<IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, (int Code, string Output)> Run = (
        command,
        environment
    ) =>
    {
        var start = new System.Diagnostics.ProcessStartInfo(command[0])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in command.Skip(1))
            start.ArgumentList.Add(argument);
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
            start.Environment[name] = value;
        try
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)
                ?? throw new System.ComponentModel.Win32Exception();
            Task<string> output = process.StandardOutput.ReadToEndAsync(),
                errors = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            return (process.ExitCode, output.Result + errors.Result);
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            return (-1, command[0] + " could not be started: " + error.Message);
        }
    };

    private static readonly Dictionary<string, string> NoPrompts = new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GCM_INTERACTIVE"] = "Never",
    };

    private static string Tail(string text, int count) => text.Length > count ? text[^count..] : text;

    private static string Cache(params string[] parts) => Path.Combine([Sdk.CacheRoot, .. parts]);

    private static JsonElement Json(params string[] path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine([Sdk.Root, .. path])));
        return document.RootElement.Clone();
    }

    private static string Digest(string file, string algorithm)
    {
        using FileStream stream = File.OpenRead(file);
        return Hashes.Hex(algorithm == "sha512" ? SHA512.HashData(stream) : SHA256.HashData(stream));
    }

    /// <summary>A pinned file in the download cache; fetched once, and its hash is checked every time it is used.</summary>
    public static string Download(JsonElement record)
    {
        string url = record.GetProperty("url").GetString() ?? "",
            algorithm = record.TryGetProperty("sha512", out _) ? "sha512" : "sha256";
        string expected = record.TryGetProperty(algorithm, out JsonElement hash) ? hash.GetString() ?? "" : "";
        if (
            !url.StartsWith("https://", StringComparison.Ordinal)
            || !Regex.IsMatch(expected, "^[0-9a-f]{" + (algorithm == "sha512" ? 128 : 64) + "}$")
        )
            throw new DeviceException("Invalid tool download lock");
        // The last part of the address, decoded: a release may be named "0.12.0+dev" and addressed as "0.12.0%2Bdev".
        string name = Uri.UnescapeDataString(url[(url.LastIndexOf('/') + 1)..]);
        if (!ArchiveName().IsMatch(name))
            throw new DeviceException("Unsafe tool archive filename");
        string folder = Cache("downloads", expected[..20]),
            file = Path.Combine(folder, name),
            partial = file + ".partial";
        Directory.CreateDirectory(folder);
        if (File.Exists(file))
            return Digest(file, algorithm) == expected
                ? file
                : throw new DeviceException("Cached tool checksum mismatch: " + name);
        using (FileStream output = File.Create(partial))
            Fetch(url, output);
        if (Digest(partial, algorithm) != expected)
            throw new DeviceException("Downloaded tool checksum mismatch; nothing was installed");
        File.Move(partial, file);
        return file;
    }

    private static void SafeMember(string name)
    {
        if (name.StartsWith('/') || name.Contains('\\') || name.Contains(':') || name.Split('/').Contains(".."))
            throw new DeviceException("Unsafe archive member");
    }

    /// <summary>Unpack a zip or tar archive whose members stay inside the destination and are plain files and folders.</summary>
    public static void Unpack(string archive, string destination)
    {
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using ZipArchive zip = ZipFile.OpenRead(archive);
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    SafeMember(entry.FullName);
                    // The upper half of the attributes carries the Unix file type; a symbolic link is 0120000.
                    if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                        throw new DeviceException("Archive symlink rejected");
                }
                Directory.CreateDirectory(destination);
                zip.ExtractToDirectory(destination, overwriteFiles: true);
            }
            catch (InvalidDataException error)
            {
                throw new DeviceException("The archive is damaged: " + error.Message);
            }
            return;
        }
        string tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
        if (!File.Exists(tar))
            throw new DeviceException("Unpacking this archive needs the tar program of Windows 10 or later");
        (int listed, string listing) = Run([tar, "-tvf", archive], null);
        if (listed != 0)
            throw new DeviceException("The archive cannot be read: " + Tail(listing, 600));
        foreach (string line in listing.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // "drwxr-xr-x  0 user group  0 Jan  1  2025 path": the first character is the member type.
            if (line[0] is not ('-' or 'd'))
                throw new DeviceException("Archive links/devices rejected");
            string[] fields = line.TrimEnd('\r').Split(' ', 9, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 9)
                throw new DeviceException("The archive listing was not understood");
            SafeMember(fields[8]);
        }
        Directory.CreateDirectory(destination);
        (int code, string output) = Run([tar, "-xf", archive, "-C", destination], null);
        if (code != 0)
            throw new DeviceException("The archive could not be unpacked: " + Tail(output, 600));
    }

    /// <summary>A pinned archive unpacked once into the component cache; returns the one executable it must contain.</summary>
    private static string ArchiveInstall(JsonElement record, string key, string executable)
    {
        string archive = Download(record);
        string expected = (
            record.TryGetProperty("sha256", out JsonElement hash) ? hash : record.GetProperty("sha512")
        ).GetString()!;
        string destination = Cache("components", key + "-" + expected[..16]),
            marker = Path.Combine(destination, "verified-install.json");
        if (!File.Exists(marker))
        {
            if (
                Directory.Exists(destination)
                && Directory
                    .EnumerateFileSystemEntries(destination, "*", SearchOption.AllDirectories)
                    .Any(path => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            )
                throw new DeviceException("Linked tool staging directory");
            Unpack(archive, destination);
            File.WriteAllBytes(marker, CanonicalJson.Bytes(new Dictionary<string, object?> { ["archive"] = expected }));
        }
        List<string> matches = Directory.EnumerateFiles(destination, executable, SearchOption.AllDirectories).ToList();
        return matches.Count == 1
            ? matches[0]
            : throw new DeviceException("Installed tool executable was not uniquely found: " + key);
    }

    /// <summary>Install the pinned LLVM into a new folder. An interrupted download or unpack leaves nothing under the final names.</summary>
    public static Dictionary<string, object?> InstallLlvm(string destination)
    {
        JsonElement record = Json("tooling", "toolchain-lock.json").GetProperty("llvm");
        string version = record.GetProperty("version").GetString()!,
            expected = record.GetProperty("archiveSha256").GetString()!;
        destination = Path.GetFullPath(destination);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new DeviceException("Tool installation destination must be new");
        Directory.CreateDirectory(Cache("downloads"));
        string archive = Cache("downloads", "llvm-" + version + ".tar.xz"),
            partial = archive + ".partial";
        if (!File.Exists(archive))
        {
            File.Delete(partial);
            using (FileStream output = File.Create(partial))
                Fetch(record.GetProperty("url").GetString()!, output);
            File.Move(partial, archive);
        }
        if (Digest(archive, "sha256") != expected)
            throw new DeviceException("LLVM archive checksum mismatch; archive preserved for diagnosis");
        string staging = destination + ".partial";
        if (Directory.Exists(staging))
            Directory.Delete(staging, true);
        try
        {
            Unpack(archive, staging);
            Directory.Move(staging, destination);
        }
        catch
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, true);
            throw;
        }
        return new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["destination"] = destination,
            ["version"] = version,
            ["sha256"] = expected,
        };
    }

    /// <summary>A source tree at one pinned commit. An existing tree that differs from its pin is never overwritten.</summary>
    private static string GitInstall(string url, string commit, string folder, bool recursive = false)
    {
        if (!Regex.IsMatch(commit, "^[0-9a-f]{40}$"))
            throw new DeviceException("Tool SDK must pin a full commit");
        string Git(params string[] arguments)
        {
            (int code, string output) = Run(["git", .. arguments], NoPrompts);
            return code == 0
                ? output.Trim()
                : throw new DeviceException("SDK source setup failed: " + Tail(output, 1600));
        }
        void Submodules()
        {
            if (recursive)
                Git(
                    "-C",
                    folder,
                    "-c",
                    "core.longpaths=true",
                    "submodule",
                    "update",
                    "--init",
                    "--recursive",
                    "--depth=1"
                );
        }
        string marker = Path.Combine(folder, ".nilframework-sdk-setup.json");
        byte[] identity = CanonicalJson.Bytes(new Dictionary<string, object?> { ["url"] = url, ["commit"] = commit });
        if (Directory.Exists(Path.Combine(folder, ".git")))
        {
            (int known, string head) = Run(["git", "-C", folder, "rev-parse", "--verify", "HEAD"], NoPrompts);
            if (known == 0)
            {
                if (
                    head.Trim() != commit
                    || Git("-C", folder, "status", "--porcelain", "--untracked-files=no").Length > 0
                )
                    throw new DeviceException("Existing SDK cache differs from its pin; it was not overwritten");
                Submodules();
                return folder;
            }
            bool ours = File.Exists(marker);
            if (ours)
            {
                using JsonDocument saved = JsonDocument.Parse(File.ReadAllBytes(marker));
                ours = CanonicalJson.Bytes(saved.RootElement).AsSpan().SequenceEqual(identity);
            }
            if (!ours)
                throw new DeviceException("Unknown incomplete SDK cache; it was not overwritten");
        }
        else
        {
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                throw new DeviceException("SDK source destination must be new");
            Directory.CreateDirectory(folder);
            Git("init", folder);
            File.WriteAllBytes(marker, identity);
            // The marker is ours, not the SDK's: a check for a clean checkout must not see it.
            Directory.CreateDirectory(Path.Combine(folder, ".git", "info"));
            File.AppendAllText(Path.Combine(folder, ".git", "info", "exclude"), Path.GetFileName(marker) + "\n");
        }
        Git("-C", folder, "-c", "core.longpaths=true", "fetch", "--depth=1", url, commit);
        Git("-C", folder, "checkout", "--detach", commit);
        Submodules();
        return folder;
    }

    public static Dictionary<string, object?> Tools(Profile profile, bool model)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitOperatingSystem)
            throw new DeviceException("Automatic host tool setup currently supports Windows x64");
        JsonElement toolLock = Json("tooling", "device-tools-lock.json");
        string state = Cache("tools.json");
        var saved = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (File.Exists(state))
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(state));
            foreach (JsonProperty entry in document.RootElement.EnumerateObject())
                if (entry.Value.ValueKind == JsonValueKind.String)
                    saved[entry.Name] = entry.Value.GetString()!;
        }
        Dictionary<string, string?> tools = Toolset.Discover();
        var changes = new List<string>();
        var warnings = new List<string>();
        var versions = (
            (List<Dictionary<string, object?>>)Toolset.Doctor(profile, tools, model)["versions"]!
        ).ToDictionary(row => (string)row["tool"]!, row => (bool)row["versionMatches"]!);
        bool Unusable(string name) =>
            tools.GetValueOrDefault(name) is null || (versions.TryGetValue(name, out bool matches) && !matches);
        string platform = profile.Platform;

        if (Unusable("dotnet"))
        {
            tools["dotnet"] = ArchiveInstall(toolLock.GetProperty("dotnet"), "dotnet", "dotnet.exe");
            changes.Add("dotnet");
        }
        if (Unusable("llvm-bin"))
        {
            string destination = Cache("components", "llvm-20.1.8");
            InstallLlvm(destination);
            tools["llvm-bin"] = Path.GetDirectoryName(
                Directory.EnumerateFiles(destination, "clang.exe", SearchOption.AllDirectories).First()
            );
            changes.Add("llvm");
        }
        if (platform != "ESP32" && Unusable("arm-toolchain"))
        {
            tools["arm-toolchain"] = Path.GetDirectoryName(
                Path.GetDirectoryName(ArchiveInstall(toolLock.GetProperty("arm"), "arm", "arm-none-eabi-gcc.exe"))
            );
            changes.Add("arm");
        }

        // The Python environment of the build backends and of the debug adapter.
        string host = Cache("host-python"),
            hostPython = Path.Combine(host, "Scripts", "python.exe");
        string basePython = NilFramework.Device.Tools.Find("python")
            ?? (
                File.Exists(hostPython)
                    ? hostPython
                    : throw new DeviceException(
                        "Python is required to prepare the build backends; install Python 3 or name it with \"python\" in the tool settings"
                    )
            );
        if (!File.Exists(hostPython))
        {
            (int made, string said) = Run([basePython, "-m", "venv", host], null);
            if (made != 0)
                throw new DeviceException("The host Python environment could not be created: " + Tail(said, 1200));
            changes.Add("host-python");
        }
        var packages = new List<(string Name, string Module, string Version)>
        {
            ("pyserial", "serial", "3.5"),
            ("unicorn", "unicorn", "2.1.4"),
        };
        if (tools.GetValueOrDefault("cmake") is null)
            packages.Add(("cmake", "cmake", "3.31.6"));
        if (tools.GetValueOrDefault("ninja") is null)
            packages.Add(("ninja", "ninja", "1.13.0"));
        foreach ((string name, string module, string version) in packages)
        {
            (int present, _) = Run(
                [
                    hostPython,
                    "-c",
                    $"import {module};import importlib.metadata as m;assert m.version('{name}')=='{version}'",
                ],
                null
            );
            if (present == 0)
                continue;
            string wheel = Download(toolLock.GetProperty("wheels").GetProperty(name));
            (int installed, string output) = Run(
                [hostPython, "-m", "pip", "install", "--disable-pip-version-check", "--no-index", "--no-deps", wheel],
                null
            );
            if (installed != 0)
                throw new DeviceException("Host package setup failed: " + Tail(output, 2400));
            changes.Add(name);
        }
        saved["python"] = hostPython;
        foreach (string key in new[] { "cmake", "ninja" })
            tools[key] ??= Path.Combine(host, "Scripts", key + ".exe");

        string target = !model || platform == "ESP32" ? platform : "MODEL",
            sources = Cache("sources");
        JsonElement sdkLock = Json("tooling", "toolchain-lock.json");
        if (target == "RP2354" && tools.GetValueOrDefault("pico-sdk") is null)
        {
            string commit = sdkLock.GetProperty("picoSdkCommit").GetString()!;
            tools["pico-sdk"] = GitInstall(
                "https://github.com/raspberrypi/pico-sdk.git",
                commit,
                Path.Combine(sources, "pico-" + commit[..12]),
                recursive: true
            );
            changes.Add("pico-sdk");
        }
        if (target == "RP2354" && tools.GetValueOrDefault("picotool-dir") is null)
        {
            tools["picotool-dir"] = Path.GetDirectoryName(
                ArchiveInstall(toolLock.GetProperty("picotool"), "picotool", "picotool.exe")
            );
            changes.Add("picotool");
        }
        if (target == "STM32")
        {
            tools["vendor-root"] ??= Path.Combine(sources, "stm32");
            JsonElement family = Json("tooling", "stm32-family-lock.json")
                .GetProperty("families")
                .EnumerateArray()
                .First(row => row.GetProperty("family").GetString() == profile.Family);
            foreach (string kind in new[] { "hal", "device" })
            {
                JsonElement item = family.GetProperty(kind);
                GitInstall(
                    "https://github.com/" + item.GetProperty("repository").GetString() + ".git",
                    item.GetProperty("commit").GetString()!,
                    Path.Combine(tools["vendor-root"]!, item.GetProperty("directory").GetString()!)
                );
            }
            tools["cmsis-core"] ??= GitInstall(
                "https://github.com/ARM-software/CMSIS_5.git",
                toolLock.GetProperty("cmsisCommit").GetString()!,
                Path.Combine(sources, "cmsis5")
            );
        }
        if (target == "ESP32" && tools.GetValueOrDefault("esp-idf") is null)
        {
            tools["esp-idf"] = GitInstall(
                "https://github.com/espressif/esp-idf.git",
                "fff9895c82d744c7237be8847347bdd1b07c6643",
                Path.Combine(sources, "esp-idf-6.1"),
                recursive: true
            );
            changes.Add("esp-idf");
        }
        if (
            target == "ESP32"
            && (
                tools.GetValueOrDefault("idf-python") is null
                || tools.GetValueOrDefault("riscv-gcc") is null
                || tools.GetValueOrDefault("riscv-gdb") is null
            )
        )
        {
            // The vendor's own installer chooses and verifies the ESP-IDF tools.
            string espressif = tools.GetValueOrDefault("idf-tools") is string existing
                ? Path.GetDirectoryName(existing)!
                : Cache("esp-idf-tools");
            var environment = new Dictionary<string, string> { ["IDF_TOOLS_PATH"] = espressif };
            string script = Path.Combine(tools["esp-idf"]!, "tools", "idf_tools.py");
            foreach (
                string[] arguments in new[] { new[] { "install", "--targets", "esp32c6" }, ["install-python-env"] }
            )
            {
                (int code, string output) = Run([basePython, script, "--non-interactive", .. arguments], environment);
                if (code != 0)
                    throw new DeviceException("ESP-IDF tool setup failed: " + Tail(output, 2400));
            }
            tools["idf-tools"] = Path.Combine(espressif, "tools");
            string environments = Path.Combine(espressif, "python_env");
            tools["idf-python"] = (
                Directory.Exists(environments)
                    ? Directory
                        .EnumerateDirectories(environments)
                        .Order(StringComparer.Ordinal)
                        .Select(folder => Path.Combine(folder, "Scripts", "python.exe"))
                        .LastOrDefault(File.Exists)
                    : null
            ) ?? throw new DeviceException("ESP-IDF Python environment was not found after setup");
            changes.Add("esp-idf-tools");
        }
        if (target == "ESP32" && tools.GetValueOrDefault("bearssl") is null)
        {
            // Only projects with NilFrameworkTls build it, so a failed download does not stop the setup.
            JsonElement tls = Json("tests", "compatibility", "bearssl-tls.lock.json");
            string commit = tls.GetProperty("commit").GetString()!;
            try
            {
                tools["bearssl"] = GitInstall(
                    tls.GetProperty("repository").GetString()!,
                    commit,
                    Path.Combine(sources, "bearssl-" + commit[..12])
                );
                changes.Add("bearssl");
            }
            catch (DeviceException error)
            {
                warnings.Add("The BearSSL sources for NilFrameworkTls were not installed: " + error.Message);
            }
        }
        if (target == "NRF54L15" && tools.GetValueOrDefault("workspace") is null)
        {
            string workspace = Path.Combine(sources, "nrf54-zephyr");
            foreach (
                JsonElement repository in Json("tooling", "nrf54-sdk-lock.json")
                    .GetProperty("repositories")
                    .EnumerateArray()
            )
                GitInstall(
                    repository.GetProperty("url").GetString()!,
                    repository.GetProperty("commit").GetString()!,
                    Path.Combine(workspace, repository.GetProperty("path").GetString()!)
                );
            tools["workspace"] = workspace;
            changes.Add("zephyr");
        }
        if (target == "NRF54L15" && tools.GetValueOrDefault("zephyr-python") is null)
        {
            (int code, string output) = Run(
                [
                    hostPython,
                    "-m",
                    "pip",
                    "install",
                    "-r",
                    Path.Combine(tools["workspace"]!, "zephyr", "scripts", "requirements-base.txt"),
                ],
                null
            );
            if (code != 0)
                throw new DeviceException("Zephyr host requirements failed: " + Tail(output, 1600));
            tools["zephyr-python"] = hostPython;
            changes.Add("zephyr-host");
        }
        if (target is "STM32" or "RP2354" && tools.GetValueOrDefault("openocd") is null)
        {
            tools["openocd"] = ArchiveInstall(toolLock.GetProperty("openocd"), "openocd", "openocd.exe");
            changes.Add("openocd");
        }

        foreach ((string key, string? value) in tools)
            if (!string.IsNullOrEmpty(value))
                saved[key] = value;
        if (tools.GetValueOrDefault("arm-toolchain") is string arm)
            saved["gdb"] = Path.Combine(arm, "bin", "arm-none-eabi-gdb.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(state)!);
        File.WriteAllBytes(state, CanonicalJson.Bytes(saved));
        // The final answer describes what a later build will find: the saved choices, not this run's overrides.
        Dictionary<string, string> overrides = NilFramework.Device.Tools.Overrides;
        Dictionary<string, object?> doctor;
        try
        {
            NilFramework.Device.Tools.Overrides = new Dictionary<string, string>(saved);
            doctor = Toolset.Doctor(profile, Toolset.Discover(), model);
        }
        finally
        {
            NilFramework.Device.Tools.Overrides = overrides;
        }
        return new Dictionary<string, object?>
        {
            ["result"] = doctor["result"],
            ["changes"] = changes,
            ["warnings"] = warnings,
            ["python"] = hostPython,
            ["doctor"] = doctor,
            ["vendorDebugTools"] =
                "SEGGER tools and USB drivers remain vendor-managed; no driver/EULA changes were made",
        };
    }

    [GeneratedRegex("^[A-Za-z0-9_.+-]+$")]
    private static partial Regex ArchiveName();
}
