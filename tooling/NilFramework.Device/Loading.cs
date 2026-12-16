using System.Text.Json;

namespace NilFramework.Device;

/// <summary>Loading a verified build into a board without a debug probe.</summary>
internal static class Loading
{
    /// <summary>Replaceable in tests: the loaders on the bus, opening one, and waiting.</summary>
    public static Func<List<string>> ConnectedLoaders = UsbLoader.Connected;
    public static Func<string?, (IDfuDevice Device, string Layout, IDisposable Owner)> OpenLoader = serial =>
    {
        UsbLoader loader = UsbLoader.Open(serial);
        return (loader, loader.Layout, loader);
    };
    public static Action<int> Pause = Thread.Sleep;

    /// <summary>Load through the chip's system loader that a person started with the BOOT button.</summary>
    public static Dictionary<string, object?> ThroughUsbLoader(BuildReport report, string? serial, bool execute)
    {
        RequireStm32(report);
        RequireNoBooter(report);
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "flash",
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = !execute,
            ["loader"] = "stm32-usb-dfu",
            ["boardCheck"] = "declared Flash layout only",
        };
        if (!execute)
            return result;
        DfuResult written = Program(report, serial);
        Add(result, written);
        return result;
    }

    /// <summary>
    /// Load a board whose firmware is reached through the chip's own USB port. The running
    /// firmware identifies the board, then restarts into the chip's USB loader. That loader is a
    /// different USB device; it is recognized as the only loader that appears after the restart,
    /// because some chips (H743) report a loader serial number that is not unique.
    /// </summary>
    public static Dictionary<string, object?> ThroughRunningFirmware(
        BuildReport report,
        string port,
        bool execute,
        bool loaderReady = false
    )
    {
        RequireStm32(report);
        string? transport = Stm32Agent.Transport(report.Profile.Id, report.Profile.Family);
        if (transport == "uart")
            return report.BehindBooter
                ? BehindBooter(report, port, execute)
                : ThroughChipUart(report, port, execute, loaderReady);
        if (loaderReady)
            throw new DeviceException(
                "This board's chip loader is a USB device; start it with the BOOT button and load with --connection usb-dfu"
            );
        if (transport != "usb")
            throw new DeviceException(
                "The Debug firmware of this board has no debug port that can restart it into a loader"
            );
        RequireNoBooter(report);
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "flash",
            ["port"] = port,
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = true,
            ["loader"] = "stm32-usb-dfu",
            ["boardCheck"] = "board identity reported by the running firmware",
        };
        if (!execute)
            return result;
        JsonElement expected = report.Identity
            ?? throw new DeviceException("The build carries no board identity; rebuild with the current SDK");
        Identification found = Agent.Identify(port);
        if (found.Status != "firmware")
            throw new DeviceException(
                found.Reason
                    + "; nothing was erased. Start the chip loader with the BOOT button and load with --connection usb-dfu."
            );
        JsonElement before = found.Identity!.Value;
        if (!SameBoard(before, expected))
            throw new DeviceException(
                $"The board on {port} is {Field(before, "boardId")} {Field(before, "revision")}, not the project board {Field(expected, "boardId")}; nothing was erased"
            );
        List<string> present = ConnectedLoaders();
        if (present.Count > 0)
            throw new DeviceException(
                $"An STM32 USB loader is already connected ({string.Join(", ", present.Order())}); disconnect it so the loader of this board cannot be confused with it. Nothing was erased."
            );
        Agent.RestartIntoLoader(port);
        List<string> appeared = [];
        for (int attempt = 0; attempt < 40 && appeared.Count == 0; attempt++)
        {
            Pause(250);
            appeared = ConnectedLoaders();
        }
        if (appeared.Count == 0)
            throw new DeviceException(
                "The board left its firmware but its USB loader did not appear; nothing was erased. On Windows the loader needs the WinUSB driver."
            );
        if (appeared.Count != 1)
            throw new DeviceException("More than one STM32 USB loader appeared; nothing was erased");
        DfuResult written = Program(report, appeared[0]);
        Identification after = new("silent", port, null, null);
        for (int attempt = 0; attempt < 20 && after.Status != "firmware"; attempt++)
        {
            Pause(500);
            try
            {
                after = Agent.Identify(port);
            }
            catch (Exception error) when (error is DeviceException or IOException) { } // The serial port has not come back yet.
        }
        Add(result, written);
        result["requiresExplicitExecution"] = false;
        result["previousIdentity"] = before;
        result["runningIdentity"] = after.Identity;
        bool running =
            after.Identity is JsonElement now
            && CanonicalJson.Bytes(now).AsSpan().SequenceEqual(CanonicalJson.Bytes(expected));
        result["runningBuildVerified"] = running;
        // Firmware without the agent (Release) cannot answer; the readback already proved the Flash contents.
        if (after.Identity is not null && !running)
            throw new DeviceException("The board restarted, but reports a different build than the one just written");
        return result;
    }

    private static DfuResult Program(BuildReport report, string? serial)
    {
        (IDfuDevice device, string layout, IDisposable owner) = OpenLoader(serial);
        using (owner)
            return Dfu.Program(
                device,
                layout,
                File.ReadAllBytes(report.Artifact),
                report.Profile.FlashBytes,
                pause: Pause
            );
    }

    private static void Add(Dictionary<string, object?> result, DfuResult written)
    {
        result["executed"] = true;
        result["flashed"] = true;
        result["requiresExplicitExecution"] = false;
        result["erasedSectors"] = written.ErasedSectors;
        result["bytes"] = written.Bytes;
        result["readbackVerified"] = true;
        result["started"] = written.Started;
    }

    private static void RequireStm32(BuildReport report)
    {
        if (report.Model)
            throw new DeviceException("A CPU model ELF cannot be loaded on hardware");
        if (report.Profile.Platform != "STM32")
            throw new DeviceException("Loading without a probe is implemented for STM32 only");
    }

    private static void RequireNoBooter(BuildReport report)
    {
        if (report.BehindBooter)
            throw new DeviceException(
                "This build is linked behind the NilFramework bootloader, which this board's USB loader path does not use"
            );
    }

    private static JsonElement RunningBoard(
        BuildReport report,
        string port,
        JsonElement expected,
        Identification found,
        string otherwise
    )
    {
        if (found.Status != "firmware")
            throw new DeviceException(found.Reason + "; nothing was erased. " + otherwise);
        JsonElement before = found.Identity!.Value;
        if (!SameBoard(before, expected))
            throw new DeviceException(
                $"The board on {port} is {Field(before, "boardId")} {Field(before, "revision")}, not the project board {Field(expected, "boardId")}; nothing was erased"
            );
        return before;
    }

    private static void Finish(
        Dictionary<string, object?> result,
        string port,
        JsonElement expected,
        JsonElement? before,
        bool mayStayInBooter
    )
    {
        Pause(1000);
        Identification after = Agent.Identify(port);
        JsonElement? running = after.Status == "firmware" ? after.Identity : null;
        bool verified =
            running is JsonElement now
            && CanonicalJson.Bytes(now).AsSpan().SequenceEqual(CanonicalJson.Bytes(expected));
        result["executed"] = true;
        result["flashed"] = true;
        result["requiresExplicitExecution"] = false;
        result["writeReadbackVerified"] = true;
        result["previousIdentity"] = before;
        result["runningIdentity"] = running;
        result["runningBuildVerified"] = verified;
        if (!mayStayInBooter && after.Status == "booter")
            throw new DeviceException("The image was written and recorded, but the board stayed in its bootloader");
        // Firmware without the agent (Release) cannot answer; the readback already proved the Flash contents.
        if (running is not null && !verified)
            throw new DeviceException("The board restarted, but reports a different build than the one just written");
    }

    /// <summary>
    /// Load over the board's console UART through the serial loader in the chip's system memory.
    /// The running firmware must identify itself as the project's board before anything is erased.
    /// <paramref name="loaderReady"/> is for a blank or silent board that a person has put into
    /// the chip loader: then only the chip type can be checked.
    /// </summary>
    private static Dictionary<string, object?> ThroughChipUart(
        BuildReport report,
        string port,
        bool execute,
        bool loaderReady
    )
    {
        int product = UartLoader.ProductOf(report.Profile.Chip);
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "flash",
            ["port"] = port,
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = true,
            ["boardCheck"] = loaderReady ? "chip type only" : "board identity reported by the running firmware",
            ["chipProductId"] = product,
            ["loader"] = "stm32-uart",
        };
        if (!execute)
            return result;
        JsonElement expected = report.Identity
            ?? throw new DeviceException("The build carries no board identity; rebuild with the current SDK");
        JsonElement? before = null;
        if (!loaderReady)
        {
            Identification found = Agent.Identify(port);
            if (found.Status == "booter")
                throw new DeviceException(
                    "The board carries the NilFramework bootloader, but this build is linked without it; nothing was erased. Set NilFrameworkBootloader to true in the project and rebuild."
                );
            before = RunningBoard(
                report,
                port,
                expected,
                found,
                "A blank board needs its chip loader started by hand first; then add --bootloader-ready."
            );
            Agent.RestartIntoLoader(port);
            Pause(600);
        }
        UartLoadResult written;
        try
        {
            using IAgentLink link = Agent.OpenForChipLoader(port);
            link.DiscardInput();
            written = UartLoader.Program(link, File.ReadAllBytes(report.Artifact), product, report.Profile.FlashBytes);
        }
        catch (DeviceException error)
            when (error.Message.StartsWith("Bootloader timeout: no answer to synchronization", StringComparison.Ordinal)
            )
        {
            // Firmware built for the NilFramework bootloader restarts into that one, which does
            // not speak the chip loader's protocol. The question can only be asked now: before
            // the synchronization byte it would have spoiled the chip loader's rate measurement.
            if (!loaderReady && Agent.Identify(port).Status == "booter")
                throw new DeviceException(
                    "The board carries the NilFramework bootloader, but this build is linked without it; nothing was erased. The board is now waiting in its bootloader. Set NilFrameworkBootloader to true in the project and rebuild."
                );
            throw;
        }
        result["erasedPages"] = written.ErasedPages;
        result["bytes"] = written.Bytes;
        result["started"] = written.Started;
        Finish(result, port, expected, before, mayStayInBooter: true);
        return result;
    }

    /// <summary>
    /// Put the NilFramework bootloader on a board through the chip's own serial loader. This
    /// replaces the start of Flash, so the application on the board stops being startable; it
    /// has to be rebuilt for the bootloader and loaded through it.
    /// </summary>
    public static Dictionary<string, object?> InstallBooter(
        Profile profile,
        string port,
        string output,
        bool execute,
        bool loaderReady
    )
    {
        BooterLayout rows = Booter.Layout(profile);
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "install-bootloader",
            ["port"] = port,
            ["boardId"] = profile.Id,
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = true,
            ["boardCheck"] = loaderReady ? "chip type only" : "board identity reported by the running firmware",
            ["layout"] = new Dictionary<string, object?>
            {
                ["chip"] = rows.Chip,
                ["pageBytes"] = rows.PageBytes,
                ["booterBytes"] = Booter.ReservedBytes,
                ["record"] = rows.Record,
                ["appBase"] = rows.AppBase,
                ["flashEnd"] = rows.FlashEnd,
            },
        };
        if (!execute)
            return result;
        BooterBuild built = BuildBooter(profile, output);
        const string byHand = "Enter the chip loader by hand and use --bootloader-ready.";
        if (!loaderReady)
        {
            Identification found = Agent.Identify(port);
            if (found.Status == "booter")
                throw new DeviceException(
                    "A NilFramework bootloader is already running on this board; it does not replace itself. " + byHand
                );
            if (found.Status != "firmware")
                throw new DeviceException(found.Reason + "; nothing was erased. " + byHand);
            JsonElement running = found.Identity!.Value;
            if (Field(running, "boardId") != profile.Id || Field(running, "revision") != profile.Revision)
                throw new DeviceException(
                    $"The board on {port} is {Field(running, "boardId")}, not {profile.Id}; nothing was erased"
                );
            Agent.RestartIntoLoader(port);
            Pause(600);
        }
        UartLoadResult written;
        try
        {
            using IAgentLink link = Agent.OpenForChipLoader(port);
            link.DiscardInput();
            written = UartLoader.Program(
                link,
                File.ReadAllBytes(built.Artifact),
                rows.Chip,
                rows.Record - Elf.FlashBase,
                eraseAlso: [rows.Record]
            );
        }
        catch (DeviceException error)
        {
            throw new DeviceException(
                error.Message
                    + ". If the board already runs firmware behind a NilFramework bootloader, enter the chip loader by hand and use --bootloader-ready."
            );
        }
        Pause(1000);
        Identification after = Agent.Identify(port);
        if (after.Status != "booter")
            throw new DeviceException("The bootloader was written and read back, but it does not answer on " + port);
        result["executed"] = true;
        result["flashed"] = true;
        result["requiresExplicitExecution"] = false;
        result["writeReadbackVerified"] = true;
        result["erasedPages"] = written.ErasedPages;
        result["bytes"] = written.Bytes;
        result["bootloader"] = new Dictionary<string, object?>
        {
            ["version"] = built.Version,
            ["flashBytes"] = built.FlashBytes,
            ["button"] = built.Button,
        };
        result["runningIdentity"] = after.Identity;
        return result;
    }

    /// <summary>Replaceable in tests: compiling the bootloader needs the Arm toolchain.</summary>
    public static Func<Profile, string, BooterBuild> BuildBooter = BooterBuild.Run;

    /// <summary>Load through the NilFramework bootloader that already lives on the board.</summary>
    private static Dictionary<string, object?> BehindBooter(BuildReport report, string port, bool execute)
    {
        var result = new Dictionary<string, object?>
        {
            ["result"] = "pass",
            ["action"] = "flash",
            ["port"] = port,
            ["executed"] = false,
            ["flashed"] = false,
            ["requiresExplicitExecution"] = true,
            ["boardCheck"] = "board identity reported by the running firmware or by the bootloader",
            ["loader"] = "nilframework-booter",
        };
        if (!execute)
            return result;
        JsonElement expected = report.Identity
            ?? throw new DeviceException("The build carries no board identity; rebuild with the current SDK");
        Identification found = Agent.Identify(port);
        JsonElement? before = null;
        if (found.Status != "booter")
        {
            before = RunningBoard(
                report,
                port,
                expected,
                found,
                "Hold the board button through a reset to enter the bootloader, or install the bootloader first."
            );
            Agent.RestartIntoLoader(port);
            Pause(300);
        }
        BooterLoadResult written;
        using (IAgentLink link = Agent.Open(port))
        {
            link.DiscardInput();
            written = Booter.Program(
                link,
                File.ReadAllBytes(report.Artifact),
                report.Profile,
                Field(expected, "buildId") ?? "unknown"
            );
        }
        result["erasedPages"] = written.ErasedPages;
        result["bytes"] = written.Bytes;
        result["crc32"] = written.Crc32;
        result["started"] = written.Started;
        Finish(result, port, expected, before, mayStayInBooter: false);
        return result;
    }

    private static bool SameBoard(JsonElement identity, JsonElement expected) =>
        new[] { "boardId", "revision", "profileHash", "runtimeAbi" }.All(key =>
            Field(identity, key) == Field(expected, key)
        );

    private static string? Field(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement found) ? found.ToString() : null;
}
