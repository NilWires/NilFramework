using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NilFramework.Device;

/// <summary>The NilFramework bootloader compiled for one board.</summary>
internal sealed record BooterBuild(string Artifact, string Version, int FlashBytes, bool Button)
{
    /// <summary>Boards with a button that keeps the chip in the bootloader when held through reset: port, clock bit, pin, active level.</summary>
    private static readonly Dictionary<string, (string Port, string Clock, int Pin, int Active)> Buttons = new()
    {
        ["nucleo-g491re"] = ("GPIOC", "RCC_AHB2ENR_GPIOCEN", 13, 1),
    };

    private static string Source => Path.Combine(Sdk.Root, "platforms", "stm32", "booter");

    /// <summary>Content identity of the bootloader sources, independent of line endings.</summary>
    public static string SourceVersion()
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in Directory.EnumerateFiles(Source).OrderBy(Path.GetFileName, StringComparer.Ordinal))
        {
            digest.AppendData(Encoding.UTF8.GetBytes(Path.GetFileName(file)));
            digest.AppendData([0]);
            digest.AppendData(
                Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(File.ReadAllBytes(file)).Replace("\r\n", "\n"))
            );
            digest.AppendData([0]);
        }
        return Hashes.Hex(digest.GetHashAndReset())[..16];
    }

    /// <summary>Compile the bootloader for one board with the pinned vendor headers.</summary>
    public static BooterBuild Run(Profile profile, string output)
    {
        BooterLayout rows = Booter.Layout(profile);
        JsonElement hardware = profile.Json.GetProperty("hardware");
        string Tool(string name) =>
            Tools.Find(name) ?? throw new DeviceException($"Building the bootloader needs the {name} tool path");
        string toolchain = Tool("arm-toolchain"),
            vendorRoot = Tool("vendor-root"),
            cmsis = Tool("cmsis-core");

        using JsonDocument families = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(Sdk.Root, "tooling", "stm32-family-lock.json"))
        );
        JsonElement vendor = families
            .RootElement.GetProperty("families")
            .EnumerateArray()
            .First(row => row.GetProperty("family").GetString() == profile.Family)
            .GetProperty("device");
        string device = Path.Combine(vendorRoot, vendor.GetProperty("directory").GetString()!);
        (int code, string revision) = Processes.Run(["git", "-C", device, "rev-parse", "HEAD"], 30);
        if (code != 0 || revision.Trim() != vendor.GetProperty("commit").GetString())
            throw new DeviceException("The vendor device headers are not at the pinned revision: " + device);

        Directory.CreateDirectory(output);
        uint ramBase = hardware.GetProperty("ramBase").GetUInt32(),
            ramBytes = hardware.GetProperty("ramBytes").GetUInt32();
        string linkerScript = Path.Combine(output, "booter.ld"),
            elf = Path.Combine(output, "booter.elf"),
            log = Path.Combine(output, "booter.log");
        File.WriteAllText(
            linkerScript,
            File.ReadAllText(Path.Combine(Source, "booter.ld.in"))
                .Replace("@FLASH_BYTES@", Text(rows.Record - Elf.FlashBase))
                .Replace("@RAM_BASE@", Hex(ramBase))
                .Replace("@RAM_BYTES@", Text(ramBytes))
        );

        var defines = new List<(string Name, string Value)>
        {
            ("BOOTER_BOARD_ID", "\"" + profile.Id + "\""),
            ("BOOTER_REVISION", "\"" + profile.Revision + "\""),
            ("BOOTER_CHIP", Text((uint)rows.Chip)),
            ("BOOTER_APP_BASE", Hex(rows.AppBase) + "u"),
            ("BOOTER_FLASH_END", Hex(rows.FlashEnd) + "u"),
            ("BOOTER_RECORD_ADDRESS", Hex(rows.Record) + "u"),
            ("BOOTER_PAGE_BYTES", Text((uint)rows.PageBytes) + "u"),
            ("BOOTER_RAM_BASE", Hex(ramBase) + "u"),
            ("BOOTER_RAM_BYTES", Text(ramBytes) + "u"),
        };
        bool button = Buttons.TryGetValue(profile.Id, out var wiring);
        if (button)
            defines.AddRange([
                ("BOOTER_BUTTON_PORT", wiring.Port),
                ("BOOTER_BUTTON_CLOCK", wiring.Clock),
                ("BOOTER_BUTTON_PIN", Text((uint)wiring.Pin)),
                ("BOOTER_BUTTON_ACTIVE", Text((uint)wiring.Active)),
            ]);

        string compiler = Path.Combine(
            toolchain,
            "bin",
            OperatingSystem.IsWindows() ? "arm-none-eabi-gcc.exe" : "arm-none-eabi-gcc"
        );
        List<string> command =
        [
            compiler,
            "-mcpu=" + hardware.GetProperty("cpu").GetString(),
            "-mthumb",
            "-mfloat-abi=soft",
            "-std=c11",
            "-Os",
            "-g",
            "-ffreestanding",
            "-fno-builtin",
            "-fno-strict-aliasing",
            "-ffunction-sections",
            "-fdata-sections",
            "-Wall",
            "-Wextra",
            "-Werror",
            "-D" + hardware.GetProperty("define").GetString(),
            .. defines.Select(define => $"-D{define.Name}={define.Value}"),
            "-I" + Source,
            "-I" + Path.Combine(device, "Include"),
            "-I" + Path.Combine(cmsis, "CMSIS", "Core", "Include"),
            "-nostdlib",
            "-nostartfiles",
            "-Wl,--gc-sections",
            "-Wl,-Map=" + Path.Combine(output, "booter.map"),
            "-T",
            linkerScript,
            Path.Combine(Source, "booter.c"),
            Path.Combine(Source, "g4.c"),
            "-o",
            elf,
        ];
        (int result, string text) = Processes.Run(command, 120);
        File.WriteAllText(log, text);
        if (result != 0)
            throw new DeviceException("The bootloader did not build; see " + log);

        byte[] image = File.ReadAllBytes(elf);
        int used = Elf.Segments(image, Elf.FlashBase, rows.Record - Elf.FlashBase).Sum(segment => segment.Data.Length);
        var built = new BooterBuild(elf, SourceVersion(), used, button);
        File.WriteAllText(
            Path.Combine(output, "booter.json"),
            JsonSerializer.Serialize(
                new Dictionary<string, object?>
                {
                    ["format"] = 1,
                    ["result"] = "pass",
                    ["boardId"] = profile.Id,
                    ["revision"] = profile.Revision,
                    ["version"] = built.Version,
                    ["artifact"] = elf,
                    ["artifactSha256"] = Hashes.Hex(SHA256.HashData(image)),
                    ["flashBytes"] = used,
                    ["button"] = button,
                },
                new JsonSerializerOptions { WriteIndented = true }
            )
        );
        return built;
    }

    private static string Text(uint value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Hex(uint value) => "0x" + value.ToString("x", CultureInfo.InvariantCulture);
}
