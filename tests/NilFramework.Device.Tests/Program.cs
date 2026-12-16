using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NilFramework.Device;

// Device tool against protocol models; no USB, no serial port, no board.
// The loader model follows ST AN3156 as the client's author understands it, extended with what
// one H743 and one F405 showed. It checks the client's logic, not the protocol itself.

const uint Base = 0x08000000;
const string F405 = "@Internal Flash  /0x08000000/04*016Kg,01*064Kg,07*128Kg";
const string H743 = "@Internal Flash   /0x08000000/16*128Kg";

var tests = new List<(string Name, Action Body)> { ("canonical JSON matches the form the build hashes", () =>
    {
        using JsonDocument document = JsonDocument.Parse(
            """{"b":[1,true,null,"q\"\\\n\u0001é"],"a":{"z":0,"y":"/x"}}"""
        );
        string text = Encoding.UTF8.GetString(CanonicalJson.Bytes(document.RootElement));
        Equal("{\"a\":{\"y\":\"/x\",\"z\":0},\"b\":[1,true,null,\"q\\\"\\\\\\n\\u0001é\"]}\n", text);
        // Value computed by the build tooling for {"files":{"a":"1"},"root":"x"}.
        Equal(
            Hashes.Hex(SHA256.HashData(Encoding.UTF8.GetBytes("{\"files\":{\"a\":\"1\"},\"root\":\"x\"}\n"))),
            CanonicalJson.Sha256(
                new Dictionary<string, object>
                {
                    ["root"] = "x",
                    ["files"] = new SortedDictionary<string, string> { ["a"] = "1" },
                }
            )
        );
    }), ("layout string", () =>
    {
        List<Sector> sectors = Dfu.ParseLayout(F405);
        Equal(12, sectors.Count);
        Equal(new Sector(Base, 16384, true), sectors[0]);
        Equal(new Sector(Base + 0x10000, 65536, true), sectors[4]);
        Equal(new Sector(Base + 0xE0000, 131072, true), sectors[^1]);
        Equal(new Sector(0x1FFFC000, 16, false), Dfu.ParseLayout("@Option Bytes  /0x1FFFC000/01*016 e")[0]);
        foreach (string bad in new[] { "Internal Flash", "@Flash/0x0800/04*016Kg", "@Flash /0x08000000/four*016Kg" })
            Throws("Unrecognized", () => Dfu.ParseLayout(bad));
    }), ("program erases touched sectors, writes, verifies and leaves", () =>
    {
        var device = new LoaderModel(F405);
        var segments = new[] { (Base, Pattern(40000, 7, 3)), (Base + 0x10000 + 6, Pattern(301, 3, 1)) };
        DfuResult result = Dfu.Program(device, F405, ElfImage(segments), 1024 * 1024, pause: _ => { });
        // 40000 bytes cover three 16 KiB sectors; the second segment lies in the 64 KiB sector.
        Equal("8000000,8004000,8008000,8010000", string.Join(",", device.Erased.Select(a => a.ToString("x"))));
        foreach ((uint address, byte[] data) in segments)
            True(device.Flash.AsSpan((int)(address - Base), data.Length).SequenceEqual(data));
        Equal((byte)0, device.Flash[0xC000]); // An untouched sector keeps its contents.
        Equal(new DfuResult(4, 40301, true), result);
        Equal((uint?)Base, device.Left);
    }), ("the device transfer size and whole Flash words are used", () =>
    {
        // H7 loaders: 1024-byte transfers and 32-byte Flash words that take one write each.
        var device = new LoaderModel(H743, block: 1024) { Word = 32 };
        var segments = new[]
        {
            (Base, Pattern(5001, 5, 1)),
            (Base + 5001 + 3, Encoding.ASCII.GetBytes("data that starts inside the same Flash word")),
        };
        Dfu.Program(device, H743, ElfImage(segments), 2 * 1024 * 1024, pause: _ => { });
        foreach ((uint address, byte[] data) in segments)
            True(device.Flash.AsSpan((int)(address - Base), data.Length).SequenceEqual(data));
        Equal(1, device.Erased.Count);
    }), ("stale state from an earlier host is cleared", () =>
    {
        foreach (byte state in new[] { Dfu.Error, Dfu.DownloadIdle, Dfu.UploadIdle })
        {
            var device = new LoaderModel(F405) { State = state, StatusCode = (byte)(state == Dfu.Error ? 3 : 0) };
            Dfu.Program(device, F405, ElfImage([(Base, Pattern(100, 1, 0))]), 1024 * 1024, pause: _ => { });
        }
    }), ("wrong Flash size or image is refused before any request", () =>
    {
        var device = new LoaderModel(F405);
        byte[] image = ElfImage([(Base, Pattern(100, 1, 0))]);
        Throws("nothing was erased", () => Dfu.Program(device, F405, image, 512 * 1024));
        Throws("outside the device Flash", () =>
            Dfu.Program(device, F405, ElfImage([(0x20000000, "ram!"u8.ToArray())]), 1024 * 1024)
        );
        Throws("does not allow", () =>
            Dfu.Program(device, "@Internal Flash  /0x08000000/04*016Ka,01*064Kg,07*128Kg", image, 1024 * 1024)
        );
        Equal(0, device.Requests);
    }), ("readback mismatch fails and does not start", () =>
    {
        var device = new LoaderModel(F405) { Stuck = 1234 };
        Throws("Readback differs", () =>
            Dfu.Program(device, F405, ElfImage([(Base, Pattern(40000, 7, 3))]), 1024 * 1024, pause: _ => { })
        );
        Equal((uint?)null, device.Left);
    }), ("device error is reported and cleared", () =>
    {
        var device = new LoaderModel(F405) { FailErase = true };
        Throws("Erase at 0x08000000 failed", () =>
            Dfu.Program(device, F405, ElfImage([(Base, Pattern(100, 1, 0))]), 1024 * 1024, pause: _ => { })
        );
        Equal(Dfu.Idle, device.State);
    }), ("agent packets and identification", () =>
    {
        Equal(
            "$qNilFrameworkInfo#" + Checksum("qNilFrameworkInfo"),
            Encoding.ASCII.GetString(Agent.Packet("qNilFrameworkInfo"))
        );
        string identity =
            """{"boardId":"stm32h743-dev","buildId":"b","format":1,"profileHash":"h","revision":"default","runtimeAbi":5}""";
        var link = new LinkModel(identity);
        Agent.Open = _ => link;
        Identification found = Agent.Identify("COM1");
        Equal("firmware", found.Status);
        Equal("stm32h743-dev", found.Identity!.Value.GetProperty("boardId").GetString());
        True(link.Sent.Contains("$D#44")); // Detached, so the program continues.
        Agent.Open = _ => new LinkModel(null);
        Equal("silent", Agent.Identify("COM1").Status);
        Agent.Open = _ => new LinkModel("""{"format":1}""");
        Equal("unknown", Agent.Identify("COM1").Status);
        Agent.Open = _ => new LinkModel("""{"boardId":"nucleo-g491re","mode":"booter"}""");
        Equal("booter", Agent.Identify("COM1").Status);
        Agent.Open = _ => new LinkModel(identity) { Corrupt = true };
        Throws("Corrupted reply", () => Agent.Identify("COM1"));
    }), ("restart is not acknowledged and a refusal stops the load", () =>
    {
        var link = new LinkModel("{}");
        Agent.Open = _ => link;
        Agent.RestartIntoLoader("COM1");
        True(link.Sent.StartsWith("$qRcmd,68612d6c6f61646572#", StringComparison.Ordinal));
        True(!link.Sent.Contains('+')); // A serial chip loader would take that byte for its baud-rate measurement.
        Agent.Open = _ => new LinkModel("{}") { RefuseLoader = true };
        Throws("did not accept", () => Agent.RestartIntoLoader("COM1"));
    }), ("agent transport per board", () =>
    {
        Equal("uart", Stm32Agent.Transport("nucleo-g491re", "G4"));
        Equal("usb", Stm32Agent.Transport("stm32h743-dev", "H7"));
        Equal("usb", Stm32Agent.Transport("sparkfun-thing-plus-stm32", "F4"));
        Equal(null, Stm32Agent.Transport("other-f4", "F4"));
    }), ("Flash words are assembled from all segments", () =>
    {
        List<Segment> runs = Elf.FlashRuns(
            [new Segment(Base + 6, [1, 2, 3]), new Segment(Base + 9, [4]), new Segment(Base + 64, [5])],
            8
        );
        Equal(2, runs.Count);
        Equal(Base, runs[0].Address);
        Equal(
            "ffffffffffff010203 04ffffffffffff".Replace(" ", ""),
            Convert.ToHexString(runs[0].Data).ToLowerInvariant()
        );
        Equal(Base + 64, runs[1].Address);
    }), ("load through running firmware: plan, success, refusals", () =>
    {
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        try
        {
            string artifact = Path.Combine(folder, "firmware.elf");
            File.WriteAllBytes(artifact, ElfImage([(Base, Pattern(200, 1, 0))]));
            BuildReport report = Report(artifact, "stm32h743-dev", "H7", "new");
            var device = new LoaderModel(H743, block: 1024) { Word = 32 };
            string running = IdentityText("stm32h743-dev", "old");
            int restarts = 0;
            List<string> stray = [];
            bool appears = true;
            Agent.Open = _ => new LinkModel(device.Left is null ? running : IdentityText("stm32h743-dev", "new"))
            {
                OnLoader = () => restarts++,
            };
            // H743 loaders all report the same serial number, which is not the board's own.
            Loading.ConnectedLoaders = () =>
                [.. stray, .. restarts > 0 && appears && device.Left is null ? new[] { "200364500000" } : []];
            var opened = new List<string?>();
            Loading.OpenLoader = serial =>
            {
                opened.Add(serial);
                return (device, H743, new Nothing());
            };
            Loading.Pause = _ => { };

            Dictionary<string, object?> plan = Loading.ThroughRunningFirmware(report, "COM9", execute: false);
            Equal(false, (bool)plan["executed"]!);
            Equal(0, restarts + device.Requests);

            running = IdentityText("nucleo-g491re", "old");
            Throws("not the project board", () => Loading.ThroughRunningFirmware(report, "COM9", execute: true));
            running = IdentityText("stm32h743-dev", "old");
            stray = ["200364500000"];
            Throws("already connected", () => Loading.ThroughRunningFirmware(report, "COM9", execute: true));
            stray = [];
            Equal(0, restarts + device.Requests); // Nothing was contacted beyond the identity query.

            appears = false;
            Throws("USB loader did not appear", () => Loading.ThroughRunningFirmware(report, "COM9", execute: true));
            Equal(0, device.Requests);
            appears = true;
            restarts = 0;

            Dictionary<string, object?> done = Loading.ThroughRunningFirmware(report, "COM9", execute: true);
            Equal(true, (bool)done["runningBuildVerified"]!);
            Equal("200364500000", opened.Single());
            Equal((uint?)Base, device.Left);
            Equal(1, restarts);

            Throws("no debug port that can restart", () =>
                Loading.ThroughRunningFirmware(Report(artifact, "other-f4", "F4", "new"), "COM9", execute: true)
            );
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }), ("device list: what is offered for which board, and nothing is picked silently", () =>
    {
        Sdk.Root = RepositoryRoot();
        Profile g491 = RegistryProfile("nucleo-g491re"),
            f405 = RegistryProfile("sparkfun-thing-plus-stm32"),
            pico = RegistryProfile("olimex-rp2350-pico2-xl");
        var adapter = new UsbEntry("1A86", "7523", "ADAPTER01", @"USB\VID_1A86&PID_7523\ADAPTER01", ["COM8"], []);
        var unknown = new UsbEntry("1A86", "FFFF", "UNKNOWN01", @"USB\VID_1A86&PID_FFFF\UNKNOWN01", ["COM9"], []);
        var hub = new UsbEntry(
            "05E3",
            "0610",
            "6&1DD48B36&0&1",
            @"USB\VID_05E3&PID_0610\6&1DD48B36&0&1",
            ["COM4", "COM5"],
            []
        );
        var probe = new UsbEntry(
            "0483",
            "374E",
            "AABBCCDD",
            @"USB\VID_0483&PID_374E\AABBCCDD",
            ["COM7"],
            [new UsbVolume("E:\\", "NOD_G491RE")]
        );
        var loader = new UsbEntry("0483", "DF11", "3A4B5C6D7E8F", @"USB\VID_0483&PID_DF11\3A4B5C6D7E8F", [], []);

        // Any single USB serial port is offered to a board that can identify itself, without a profile entry.
        Dictionary<string, object?> list = Devices.Detect(g491, null, [adapter, unknown, hub]);
        var rows = (List<Dictionary<string, object?>>)list["devices"]!;
        Equal(
            "serial:candidate:True,serial:candidate:True",
            string.Join(",", rows.Select(r => $"{r["transport"]}:{r["match"]}:{r["requiresExplicitSelection"]}"))
        );
        // Never picked silently: the device has not been asked who it is yet.
        Equal(null, list["automaticCandidate"]);
        Equal(true, (bool)list["passive"]!);

        // A probe stays the default next to its own serial port.
        list = Devices.Detect(g491, null, [probe]);
        rows = (List<Dictionary<string, object?>>)list["devices"]!;
        Equal("serial,stlink-swd", string.Join(",", rows.Select(r => (string)r["transport"]!).Order()));
        Equal("stlink-swd:AABBCCDD", list["automaticCandidate"]);
        Equal("label-match", rows.Single(r => (string)r["transport"]! == "stlink-swd")["profileMatch"]);
        Equal("stlink-swd", Devices.Choose(list, "AABBCCDD", null)["transport"]);
        Equal("serial", Devices.Choose(list, "AABBCCDD", "serial")["transport"]);

        // The chip loader is offered to STM32 projects only.
        Equal(
            "usb-dfu:3A4B5C6D7E8F:candidate",
            string.Join(
                ",",
                ((List<Dictionary<string, object?>>)Devices.Detect(f405, null, [loader])["devices"]!).Select(r =>
                    $"{r["id"]}:{r["match"]}"
                )
            )
        );
        Equal(
            "mismatch",
            ((List<Dictionary<string, object?>>)Devices.Detect(pico, null, [loader])["devices"]!).Single()["match"]
        );
        // A board that cannot identify itself gets no serial rows.
        Equal(
            0,
            (
                (List<Dictionary<string, object?>>)
                    Devices.Detect(pico, null, [adapter with { Vid = "1A86", Pid = "FFFF" }])["devices"]!
            ).Count
        );
        Throws("exactly one matching device", () =>
            Devices.Choose(Devices.Detect(g491, null, [adapter, unknown]), null, null)
        );
    }), ("operations on the selected device: debug plan only for the build that runs", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        try
        {
            string artifact = Path.Combine(folder, "firmware.elf");
            File.WriteAllBytes(artifact, ElfImage([(Base, Pattern(200, 1, 0))]));
            File.WriteAllText(Path.ChangeExtension(artifact, ".nilframework.json"), "{}");
            BuildReport report = Report(artifact, "stm32h743-dev", "H7", "new", RegistryProfile("stm32h743-dev"));
            var board = new UsbEntry(
                "0483",
                "5740",
                "3B4C5D6E7F80",
                @"USB\VID_0483&PID_5740\3B4C5D6E7F80",
                ["COM10"],
                []
            );
            var loader = new UsbEntry("0483", "DF11", "200364500000", @"USB\VID_0483&PID_DF11\200364500000", [], []);
            var probe = new UsbEntry("0483", "374E", "AABBCCDD", @"USB\VID_0483&PID_374E\AABBCCDD", ["COM7"], []);
            string running = IdentityText("stm32h743-dev", "old");
            Agent.Open = _ => new LinkModel(running);

            Operations.ReadInventory = () => [board];
            Dictionary<string, object?> plan = Operations.Run("debug-plan", report, null, "serial", execute: false);
            Equal("COM10", ((Dictionary<string, object?>)plan["debugConfiguration"]!)["usbPort"]);
            Equal(true, (bool)plan["requiresExplicitExecution"]!);
            Throws("does not run this build", () =>
                Operations.Run("debug-plan", report, null, "serial", execute: true)
            );
            running = IdentityText("stm32h743-dev", "new");
            Equal(
                false,
                (bool)
                    Operations.Run("debug-plan", report, "3B4C5D6E7F80", "serial", execute: true)[
                        "requiresExplicitExecution"
                    ]!
            );

            Operations.ReadInventory = () => [loader];
            Throws("can only load an image", () => Operations.Run("debug-plan", report, null, null, execute: false));
            Equal("stm32-usb-dfu", Operations.Run("flash", report, null, null, execute: false)["loader"]);
            Operations.ReadInventory = () =>
                [new UsbEntry("1366", "1051", "000683123456", @"USB\VID_1366&PID_1051\000683123456", [], [])];
            Throws("exactly one matching device", () =>
                Operations.Run("flash", report, null, "jlink-swd", execute: false)
            );
            Operations.ReadInventory = () => [];
            Throws("exactly one matching device", () => Operations.Run("flash", report, null, null, execute: false));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }), ("ST-LINK: the chip is checked before OpenOCD loads, and a silent target gets one reset", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        string? cacheBefore = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
        Func<IReadOnlyList<string>, int, (int Code, string Output)> runBefore = Processes.Run;
        try
        {
            string openocd = Path.Combine(folder, "openocd.exe"),
                artifact = Path.Combine(folder, "firmware.elf");
            File.WriteAllText(openocd, "");
            File.WriteAllText(
                Path.Combine(folder, "tools.json"),
                JsonSerializer.Serialize(new Dictionary<string, string> { ["openocd"] = openocd })
            );
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", folder);
            File.WriteAllBytes(artifact, ElfImage([(Base, Pattern(200, 1, 0))]));
            File.WriteAllText(Path.ChangeExtension(artifact, ".nilframework.json"), "{}");
            Profile g491 = RegistryProfile("nucleo-g491re");
            BuildReport report = Report(artifact, g491.Id, "G4", "new", g491);
            const string serial = "001100220033004400550066";
            Operations.ReadInventory = () =>
                [
                    new UsbEntry(
                        "0483",
                        "374E",
                        serial,
                        @"USB\VID_0483&PID_374E\" + serial,
                        ["COM7"],
                        [new UsbVolume(@"E:\", "NOD_G491RE")]
                    ),
                ];

            // The model of OpenOCD: answers the identification commands, and records what else ran.
            uint idcode = 0x10016479;
            int silentChecks = 0,
                loadCode = 0;
            var ran = new List<string>();
            Processes.Run = (command, _) =>
            {
                Equal(openocd, command[0]);
                True(command.Contains("adapter serial " + serial));
                string all = string.Join(" ", command);
                if (all.Contains("NIL_IDCODE"))
                {
                    ran.Add("check");
                    True(!all.Contains("reset halt") && !all.Contains("program "));
                    if (silentChecks-- > 0)
                        return (1, "Error: init mode failed (unable to connect to the target)");
                    return (
                        0,
                        $"Info : clock speed 1000 kHz\nNIL_IDCODE=0x{idcode:x8}\nNIL_FLASH_KIB=0x200\nNIL_CPUID=0x410fc241\nNIL_STATE=running\n"
                    );
                }
                if (all.Contains("connect_assert_srst"))
                {
                    ran.Add("reset");
                    return (0, "reset");
                }
                if (all.Contains("program "))
                {
                    ran.Add("load");
                    return (loadCode, "** Verified OK **");
                }
                throw new InvalidOperationException("unexpected command: " + all);
            };

            Dictionary<string, object?> plan = Operations.Run("flash", report, null, null, execute: false);
            Equal(0, ran.Count); // A plan contacts nothing.
            True(
                ((List<List<string>>)plan["commands"]!)[0]
                    .Contains("program {" + artifact.Replace('\\', '/') + "} verify reset exit")
            );
            True(((List<List<string>>)plan["commands"]!)[0].Contains("target/stm32g4x.cfg"));
            // A path that could end the Tcl word it is quoted in is refused, not escaped.
            Throws("Unsupported Tcl", () =>
                StLink.LoadCommand(
                    Devices.Choose(Devices.Detect(g491, null, Operations.ReadInventory()), null, null),
                    g491,
                    Path.Combine(folder, "a}b.elf")
                )
            );
            // The bootloader starts only what it recorded; a probe must not write behind its back.
            Throws("starts only what was loaded through it", () =>
                Operations.Run(
                    "flash",
                    Report(artifact, g491.Id, "G4", "new", g491, booter: true),
                    null,
                    null,
                    execute: true
                )
            );
            Equal(0, ran.Count);

            Dictionary<string, object?> done = Operations.Run("flash", report, null, null, execute: true);
            Equal("check,load", string.Join(",", ran));
            Equal(true, (bool)done["writeReadbackVerified"]! && (bool)done["flashed"]!);
            Equal("0x479", ((Dictionary<string, object?>)done["verification"]!)["deviceId"]);
            Equal("** Verified OK **", File.ReadAllText(Path.Combine(folder, "flash-0.log")));

            // Another chip behind the probe: nothing is loaded and nothing is reset.
            ran.Clear();
            idcode = 0x10016468;
            Throws("Target verification failed", () => Operations.Run("flash", report, null, null, execute: true));
            Equal("check", string.Join(",", ran));
            Equal(
                "chip-mismatch",
                Operations.Verify(
                    Devices.Choose(Devices.Detect(g491, null, Operations.ReadInventory()), null, null),
                    g491
                )["status"]
            );

            // A target that does not answer is reset once, and then checked again before loading.
            ran.Clear();
            idcode = 0x10016479;
            silentChecks = 1;
            done = Operations.Run("flash", report, null, null, execute: true);
            Equal("check,reset,check,load", string.Join(",", ran));
            True(done.ContainsKey("resetConnection"));
            ran.Clear();
            silentChecks = 2;
            Throws("Target verification failed", () => Operations.Run("flash", report, null, null, execute: true));
            Equal("check,reset,check", string.Join(",", ran));

            loadCode = 1;
            silentChecks = 0;
            Throws("Flash failed", () => Operations.Run("flash", report, null, null, execute: true));

            // Debugging: a server on a local port; with execute the chip is checked, never reset.
            ran.Clear();
            Dictionary<string, object?> debug = Operations.Run("debug-plan", report, null, null, execute: true);
            Equal("check", string.Join(",", ran));
            var configuration = (Dictionary<string, object?>)debug["debugConfiguration"]!;
            string target = (string)configuration["target"]!;
            True(target.StartsWith("127.0.0.1:", StringComparison.Ordinal));
            True(((List<List<string>>)debug["commands"]!)[0].Contains("gdb_port " + target.Split(':')[1]));
            Equal("openocd", configuration["resetStrategy"]);
            Equal(false, (bool)debug["flashed"]!);
        }
        finally
        {
            Processes.Run = runBefore;
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cacheBefore);
            Directory.Delete(folder, true);
        }
    }), ("RP2350: UF2 is checked, the ROM loader is asked which chip it is, and only the project's firmware is restarted", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        string? cacheBefore = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
        Func<IReadOnlyList<string>, int, (int Code, string Output)> runBefore = Processes.Run;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "picotool"));
            File.WriteAllText(
                Path.Combine(folder, "picotool", OperatingSystem.IsWindows() ? "picotool.exe" : "picotool"),
                ""
            );
            File.WriteAllText(
                Path.Combine(folder, "tools.json"),
                JsonSerializer.Serialize(
                    new Dictionary<string, string> { ["picotool-dir"] = Path.Combine(folder, "picotool") }
                )
            );
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", folder);
            Loading.Pause = _ => { };
            Profile pico = RegistryProfile("raspberry-pi-pico-2-1.0.0");
            string artifact = Path.Combine(folder, "firmware.elf"),
                uf2 = Path.Combine(folder, "firmware.uf2");
            File.WriteAllBytes(artifact, ElfImage([(0x10000000, Pattern(200, 1, 0))]));
            File.WriteAllText(Path.ChangeExtension(artifact, ".nilframework.json"), "{}");
            byte[] Uf2(uint address, uint family = 0xe48bff59, int blocks = 2)
            {
                byte[] data = new byte[512 * blocks];
                for (int index = 0; index < blocks; index++)
                {
                    Span<byte> block = data.AsSpan(index * 512, 512);
                    uint[] header =
                    [
                        0x0a324655,
                        0x9e5d5157,
                        0x2000,
                        address + (uint)(index * 256),
                        256,
                        (uint)index,
                        (uint)blocks,
                        family,
                    ];
                    for (int word = 0; word < header.Length; word++)
                        BinaryPrimitives.WriteUInt32LittleEndian(block[(word * 4)..], header[word]);
                    BinaryPrimitives.WriteUInt32LittleEndian(block[508..], 0x0ab16f30);
                }
                return data;
            }
            File.WriteAllBytes(uf2, Uf2(0x10000000));
            Pico.CheckedUf2(uf2, 4 * 1024 * 1024);
            string bad = Path.Combine(folder, "bad.uf2");
            File.WriteAllBytes(bad, Uf2(0x10000000, family: 0xe48bff56)); // RP2040
            Throws("does not target RP2350", () => Pico.CheckedUf2(bad, 4 * 1024 * 1024));
            File.WriteAllBytes(bad, Uf2(0x10000000 + 4 * 1024 * 1024 - 256));
            Throws("flash bounds", () => Pico.CheckedUf2(bad, 4 * 1024 * 1024));
            File.WriteAllBytes(bad, Uf2(0x10000000).AsSpan(0, 700).ToArray());
            Throws("Invalid UF2 length", () => Pico.CheckedUf2(bad, 4 * 1024 * 1024));

            BuildReport Build(string build)
            {
                using JsonDocument report = JsonDocument.Parse(
                    JsonSerializer.Serialize(
                        new Dictionary<string, object?>
                        {
                            ["artifact"] = artifact,
                            ["uf2"] = uf2,
                            ["model"] = false,
                            ["configuration"] = "Debug",
                            ["identity"] = JsonDocument.Parse(IdentityText(pico.Id, build)).RootElement,
                        }
                    )
                );
                return new BuildReport { Json = report.RootElement.Clone(), Profile = pico };
            }
            const string serial = "FE00000000000002",
                probe = "E600000000000034";
            UsbEntry Rom(string number) =>
                new("2E8A", "000F", number, @"USB\VID_2E8A&PID_000F\" + number, [], [new UsbVolume(@"E:\", "RP2350")]);
            UsbEntry Firmware(string number, string port) =>
                new("2E8A", "0009", number, @"USB\VID_2E8A&PID_0009\" + number, [port], []);

            // The model: the board is in ROM mode or runs a build; picotool changes that.
            bool inRom = true;
            string runs = "old",
                package = "QFN60";
            var ran = new List<string>();
            Operations.ReadInventory = () => [inRom ? Rom(serial) : Firmware(serial, "COM12"), Firmware(probe, "COM4")];
            Agent.Open = name => new LinkModel(name == "COM12" && !inRom ? IdentityText(pico.Id, runs) : null);
            Processes.Run = (command, _) =>
            {
                True(command.Contains(serial) && !command.Contains(probe));
                ran.Add(command[1]);
                switch (command[1])
                {
                    case "info":
                        return inRom
                            ? (
                                0,
                                $"Device Information\n type:                   RP2350\n package:                {package}\n flash size:             4096K\n"
                            )
                            : (1, "No accessible RP-series devices in BOOTSEL mode were found");
                    case "reboot":
                        inRom = true;
                        return (0, "");
                    case "load":
                        inRom = false;
                        runs = "new";
                        return (0, "OK");
                    default:
                        throw new InvalidOperationException("unexpected picotool command " + command[1]);
                }
            };

            Dictionary<string, object?> plan = Operations.Run("flash", Build("new"), serial, null, execute: false);
            Equal(0, ran.Count);
            Equal("usb-agent", plan["afterTransport"]);
            Dictionary<string, object?> done = Operations.Run("flash", Build("new"), serial, null, execute: true);
            Equal("info,load", string.Join(",", ran));
            Equal(true, (bool)done["runningBuildVerified"]! && (bool)done["writeReadbackVerified"]!);

            // From running firmware: asked who it is, restarted, found again by serial number.
            ran.Clear();
            runs = "old";
            done = Operations.Run("flash", Build("new"), serial, null, execute: true);
            Equal("reboot,info,load", string.Join(",", ran));
            Equal(true, (bool)done["runningBuildVerified"]!);
            Equal(
                "COM12",
                (
                    (Dictionary<string, object?>)
                        Operations.Run("debug-plan", Build("new"), serial, null, execute: true)["debugConfiguration"]!
                )["usbPort"]
            );
            Throws("differs from this build", () =>
                Operations.Run("debug-plan", Build("newer"), serial, null, execute: true)
            );

            // A device that does not say it is this board (a debug probe) is never restarted.
            ran.Clear();
            Throws("nothing was changed", () => Operations.Run("flash", Build("new"), probe, null, execute: true));
            Equal(0, ran.Count);

            // Another package behind the ROM loader: nothing is written.
            inRom = true;
            package = "QFN80";
            Throws("Target verification failed", () =>
                Operations.Run("flash", Build("new"), serial, null, execute: true)
            );
            Equal("info", string.Join(",", ran));
            Throws("can only load an image", () =>
                Operations.Run("debug-plan", Build("new"), serial, null, execute: false)
            );
        }
        finally
        {
            Processes.Run = runBefore;
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cacheBefore);
            Directory.Delete(folder, true);
        }
    }), ("ESP32-C6: Flash files are bounded, the chip's Flash size is asked first, and debugging needs the chip's own USB port", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        string? cacheBefore = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
        Func<IReadOnlyList<string>, int, (int Code, string Output)> runBefore = Processes.Run;
        try
        {
            string python = Path.Combine(folder, "python.exe"),
                tools = Path.Combine(folder, "tools"),
                firmware = Path.Combine(folder, "native", "firmware");
            string openocd = Path.Combine(tools, "openocd-esp32", "v1", "openocd-esp32", "bin", "openocd.exe"),
                gdb = Path.Combine(tools, "riscv32-esp-elf-gdb", "17", "bin", "riscv32-esp-elf-gdb.exe");
            foreach (string file in new[] { python, openocd, gdb })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "");
            }
            File.WriteAllText(
                Path.Combine(folder, "tools.json"),
                JsonSerializer.Serialize(
                    new Dictionary<string, string>
                    {
                        ["idf-python"] = python,
                        ["idf-tools"] = tools,
                        ["riscv-gdb"] = gdb,
                    }
                )
            );
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", folder);
            Directory.CreateDirectory(firmware);
            string artifact = Path.Combine(firmware, "app.elf");
            File.WriteAllBytes(artifact, ElfImage([(Base, Pattern(64, 1, 0))]));
            File.WriteAllText(Path.ChangeExtension(artifact, ".nilframework.json"), "{}");
            File.WriteAllBytes(Path.Combine(firmware, "bootloader.bin"), new byte[0x5000]);
            File.WriteAllBytes(Path.Combine(firmware, "app.bin"), new byte[0x9000]);
            void Layout(string files) =>
                File.WriteAllText(Path.Combine(firmware, "flasher_args.json"), "{\"flash_files\":{" + files + "}}");
            Profile c6 = RegistryProfile("esp32-c6-devkitc-1-n8");
            using JsonDocument json = JsonDocument.Parse(
                JsonSerializer.Serialize(
                    new Dictionary<string, object?>
                    {
                        ["artifact"] = artifact,
                        ["model"] = false,
                        ["configuration"] = "Debug",
                        ["backendOutput"] = Path.Combine(folder, "native"),
                    }
                )
            );
            var report = new BuildReport { Json = json.RootElement.Clone(), Profile = c6 };

            Layout("\"0x0\":\"bootloader.bin\",\"0x10000\":\"app.bin\"");
            Equal("0x0,0x10000", string.Join(",", Esp.FlashFiles(report).Select(file => file.Offset)));
            Layout("\"0x0\":\"bootloader.bin\",\"0x4000\":\"app.bin\"");
            Throws("Invalid ESP flash layout", () => Esp.FlashFiles(report)); // Overlap.
            Layout("\"0x7ff000\":\"app.bin\"");
            Throws("Invalid ESP flash layout", () => Esp.FlashFiles(report)); // Past the end of 8 MiB.
            Layout("\"0x0\":\"../../python.exe\"");
            Throws("Invalid ESP flash layout", () => Esp.FlashFiles(report)); // Outside the build.
            Layout("\"0x0\":\"bootloader.bin\",\"0x10000\":\"app.bin\"");

            const string native = "02:00:00:00:00:30";
            var own = new UsbEntry("303A", "1001", native, @"USB\VID_303A&PID_1001\" + native, ["COM13"], []);
            var bridge = new UsbEntry(
                "10C4",
                "EA60",
                "C0FFEE0000000011",
                @"USB\VID_10C4&PID_EA60\C0FFEE0000000011",
                ["COM14"],
                []
            );
            Operations.ReadInventory = () => [own, bridge];
            int megabytes = 8,
                verified = 2,
                silent = 0;
            var ran = new List<string>();
            Processes.Run = (command, _) =>
            {
                if (command[0] == openocd)
                {
                    True(
                        command.Contains("reset run")
                            && command.Contains("adapter serial {" + native + "}")
                            && !command.Contains("halt")
                    );
                    ran.Add("release");
                    return (0, "");
                }
                Equal(python, command[0]);
                True(command.Contains("esp32c6"));
                string step =
                    command.Contains("flash-id") ? "ask"
                    : command.Contains("write-flash") ? "write"
                    : "?";
                ran.Add(step + ":" + command[command.ToList().IndexOf("--port") + 1]);
                if (step == "ask" && silent-- > 0)
                    return (1, "A serial exception error occurred: Write timeout");
                return step == "ask"
                    ? (0, $"Detected flash size: {megabytes}MB\n")
                    : (0, string.Concat(Enumerable.Repeat("Hash of data verified.\n", verified)));
            };

            // The chip's own port is chosen without asking; the bridge must be named.
            Equal(
                0,
                ((List<List<string>>)Operations.Run("flash", report, null, null, execute: false)["commands"]!).Count
                    - 2
                    + ran.Count
            );
            Dictionary<string, object?> done = Operations.Run("flash", report, null, null, execute: true);
            Equal("ask:COM13,write:COM13", string.Join(",", ran));
            Equal(true, (bool)done["writeReadbackVerified"]!);
            ran.Clear();
            verified = 1;
            done = Operations.Run("flash", report, null, "esp-rom-uart", execute: true);
            Equal("ask:COM14,write:COM14", string.Join(",", ran));
            Equal(false, (bool)done["writeReadbackVerified"]!); // esptool confirmed fewer regions than were written.

            // A chip that a debug server left halted does not answer on its own USB port: it is
            // released through JTAG once and asked again. A bridge has no JTAG to do that with.
            ran.Clear();
            verified = 2;
            silent = 1;
            True(Operations.Run("flash", report, null, null, execute: true).ContainsKey("resetConnection"));
            Equal("ask:COM13,release,ask:COM13,write:COM13", string.Join(",", ran));
            ran.Clear();
            silent = 2;
            Throws("Press the RESET button", () => Operations.Run("flash", report, null, null, execute: true));
            Equal("ask:COM13,release,ask:COM13", string.Join(",", ran));
            ran.Clear();
            silent = 1;
            Throws("Press the RESET button", () =>
                Operations.Run("flash", report, null, "esp-rom-uart", execute: true)
            );
            Equal("ask:COM14", string.Join(",", ran));
            silent = 0;

            // A smaller Flash chip: nothing is written.
            ran.Clear();
            megabytes = 4;
            Throws("no images were written", () => Operations.Run("flash", report, null, null, execute: true));
            Equal("ask:COM13", string.Join(",", ran));

            Dictionary<string, object?> debug = Operations.Run("debug-plan", report, null, null, execute: false);
            var configuration = (Dictionary<string, object?>)debug["debugConfiguration"]!;
            Equal(gdb, configuration["gdbPath"]);
            List<string> server = ((List<List<string>>)debug["commands"]!)[0];
            Equal(openocd, server[0]);
            True(
                server.IndexOf("set ESP_RTOS none") is > 0 and var rtos
                    && rtos < server.IndexOf("board/esp32c6-builtin.cfg")
            ); // One thread for the adapter.
            True(
                server.Contains("adapter serial {" + native + "}")
                    && server.Contains("gdb_port " + ((string)configuration["target"]!).Split(':')[1])
            );
            Throws("no source debugger", () =>
                Operations.Run("debug-plan", report, null, "esp-rom-uart", execute: false)
            );
        }
        finally
        {
            Processes.Run = runBefore;
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cacheBefore);
            Directory.Delete(folder, true);
        }
    }), ("J-Link: the part number is read before loading, and the probe must be named", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        string? cacheBefore = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
        Func<IReadOnlyList<string>, int, (int Code, string Output)> runBefore = Processes.Run;
        try
        {
            string commander = Path.Combine(folder, "JLink.exe"),
                server = Path.Combine(folder, "JLinkGDBServerCL.exe"),
                artifact = Path.Combine(folder, "firmware.elf");
            File.WriteAllText(commander, "");
            File.WriteAllText(server, "");
            File.WriteAllText(
                Path.Combine(folder, "tools.json"),
                JsonSerializer.Serialize(
                    new Dictionary<string, string> { ["jlink"] = commander, ["jlink-server"] = server }
                )
            );
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", folder);
            File.WriteAllBytes(artifact, ElfImage([(0, Pattern(64, 1, 0))]));
            File.WriteAllText(Path.ChangeExtension(artifact, ".nilframework.json"), "{}");
            Profile nrf = RegistryProfile("nrf54l15dk");
            using JsonDocument json = JsonDocument.Parse(
                JsonSerializer.Serialize(
                    new Dictionary<string, object?>
                    {
                        ["artifact"] = artifact,
                        ["model"] = false,
                        ["configuration"] = "Debug",
                    }
                )
            );
            var report = new BuildReport { Json = json.RootElement.Clone(), Profile = nrf };
            const string serial = "001057712345";
            Operations.ReadInventory = () =>
                [new UsbEntry("1366", "1061", serial, @"USB\VID_1366&PID_1061\" + serial, ["COM20"], [])];
            string part = "00054B15";
            var ran = new List<string>();
            Processes.Run = (command, _) =>
            {
                Equal(commander, command[0]);
                True(command.Contains(serial) && command.Contains("nRF54L15_M33"));
                string script = File.ReadAllText(command[^1]);
                ran.Add(script.Contains("loadfile") ? "load" : "check");
                True(script.Contains("loadfile") || !script.Contains("erase"));
                return (0, script.Contains("loadfile") ? "O.K." : $"00FFC31C = {part}\n00FFC328 = 00000000 00000000\n");
            };

            // A J-Link says nothing about the board behind it, so it is never picked silently.
            Equal(null, Devices.Detect(nrf, null, Operations.ReadInventory())["automaticCandidate"]);
            Dictionary<string, object?> plan = Operations.Run("flash", report, serial, "jlink-swd", execute: false);
            Equal(0, ran.Count);
            Dictionary<string, object?> done = Operations.Run("flash", report, serial, "jlink-swd", execute: true);
            Equal("check,load", string.Join(",", ran));
            Equal(true, (bool)done["flashed"]!);
            True(
                File.ReadAllText(Path.Combine(folder, "flash.jlink"))
                    .Contains("loadfile \"" + artifact.Replace('\\', '/') + "\"")
            );

            ran.Clear();
            part = "00052840";
            Throws("Target verification failed", () =>
                Operations.Run("flash", report, serial, "jlink-swd", execute: true)
            );
            Equal("check", string.Join(",", ran));
            Equal(
                "chip-mismatch",
                Operations.Verify(
                    Devices.Choose(Devices.Detect(nrf, null, Operations.ReadInventory()), serial, null),
                    nrf
                )["status"]
            );

            Dictionary<string, object?> debug = Operations.Run(
                "debug-plan",
                report,
                serial,
                "jlink-swd",
                execute: false
            );
            List<string> command = ((List<List<string>>)debug["commands"]!)[0];
            Equal(server, command[0]);
            True(command.Contains("USB=" + serial) && command.Contains("-singlerun"));
            Equal("jlink", ((Dictionary<string, object?>)debug["debugConfiguration"]!)["resetStrategy"]);
        }
        finally
        {
            Processes.Run = runBefore;
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cacheBefore);
            Directory.Delete(folder, true);
        }
    }), ("UART chip loader: identify, erase touched pages, write whole words, verify, start by reset", () =>
    {
        var chip = new ChipLoaderModel(0x479);
        var segments = new[]
        {
            (Base, Pattern(5001, 7, 3)),
            (Base + 5001 + 3, Encoding.ASCII.GetBytes("data in the same Flash word")),
        };
        UartLoadResult result = UartLoader.Program(
            chip,
            ElfImage(segments),
            0x479,
            512 * 1024,
            eraseAlso: [Base + 0x3800]
        );
        // 5 KiB of image touches pages 0..2; the extra address adds its page.
        Equal("0,1,2,7", string.Join(",", chip.Erased.Order()));
        foreach ((uint address, byte[] data) in segments)
            True(chip.Flash.AsSpan((int)(address - Base), data.Length).SequenceEqual(data));
        Equal(new UartLoadResult(0x479, "G4", 4, 5028, true), result);
        Equal((uint?)0x20008000, chip.Started);
        True(chip.Ram.AsSpan(0, 24).SequenceEqual(UartLoader.ResetStub(0x20008000)));

        // The bootloader install: the image may use 14 KiB, and the record page right after it is erased too.
        var install = new ChipLoaderModel(0x479);
        Equal(
            3,
            UartLoader
                .Program(
                    install,
                    ElfImage([(Base, Pattern(3260, 7, 3))]),
                    0x479,
                    14 * 1024,
                    eraseAlso: [Base + 14 * 1024]
                )
                .ErasedPages
        );
        Equal("0,1,7", string.Join(",", install.Erased.Order()));

        // F405: sectors of different sizes, erased by sector number.
        var f4 = new ChipLoaderModel(0x413);
        UartLoader.Program(
            f4,
            ElfImage([(Base, Pattern(40000, 7, 3)), (Base + 0x10000 + 6, Pattern(20, 1, 1))]),
            0x413,
            1024 * 1024
        );
        Equal("0,1,2,4", string.Join(",", f4.Erased.Order()));

        // Another chip answers: nothing is erased or written.
        var other = new ChipLoaderModel(0x468);
        Throws("differs from the project chip", () =>
            UartLoader.Program(other, ElfImage([(Base, Pattern(100, 1, 0))]), 0x479, 512 * 1024)
        );
        Equal(0, other.Erased.Count + other.Writes);
        Throws("no answer to synchronization", () =>
            UartLoader.Program(
                new ChipLoaderModel(0x479) { Silent = true },
                ElfImage([(Base, Pattern(100, 1, 0))]),
                0x479,
                512 * 1024
            )
        );
        Equal(0x479, UartLoader.ProductOf("G491RE"));
        Throws("not available for", () => UartLoader.ProductOf("H743VI"));
    }), ("NilFramework bootloader: board check, erase, write, device-side checksum, record, start", () =>
    {
        Profile g491 = RegistryProfile("nucleo-g491re");
        BooterLayout rows = Booter.Layout(g491);
        Equal(new BooterLayout(0x479, 2048, Base + 0x3800, Base + 0x4000, Base + 512 * 1024), rows);
        Equal(0x0376e6e7u, Booter.Crc32("123456789"u8)); // CRC-32/MPEG-2 check value.
        Equal("$a}\u0003}\u0004}]}\n#", Encoding.ASCII.GetString(Booter.Packet("a#$}*"u8))[..^2]);

        var board = new BooterModel(g491.Id, "default");
        byte[] image = ElfImage([(rows.AppBase, Pattern(3000, 5, 1)), (rows.AppBase + 3000 + 2, Pattern(40, 3, 2))]);
        BooterLoadResult result = Booter.Program(board, image, g491, "build-1");
        Equal(4096, result.ErasedPages * 2048);
        Equal(3048, result.Bytes); // Whole 8-byte words up to the end of the last segment.
        Equal("build-1", board.RecordedBuild);
        True(board.Running);
        True(board.Flash.AsSpan(0, 3000).SequenceEqual(Pattern(3000, 5, 1)));

        // A board of another kind, and an image linked for no bootloader.
        Throws("reports boardId other-board", () =>
            Booter.Program(new BooterModel("other-board", "default"), image, g491, "b")
        );
        Throws("outside the device Flash", () =>
            Booter.Program(new BooterModel(g491.Id, "default"), ElfImage([(Base, Pattern(64, 1, 0))]), g491, "b")
        );
        // The device computes a different checksum: nothing is recorded or started.
        var broken = new BooterModel(g491.Id, "default") { CorruptWrite = true };
        Throws("does not hold the built image", () => Booter.Program(broken, image, g491, "b"));
        Equal(null, broken.RecordedBuild);
        True(!broken.Running);
        Throws("not available for", () => Booter.Layout(RegistryProfile("stm32h743-dev")));
    }), ("load over UART: through the chip loader, behind the bootloader, and the wrong kind of build", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        try
        {
            Profile g491 = RegistryProfile("nucleo-g491re");
            Loading.Pause = _ => { };
            string plain = Path.Combine(folder, "plain.elf"),
                behind = Path.Combine(folder, "behind.elf");
            File.WriteAllBytes(plain, ElfImage([(Base, Pattern(300, 1, 0))]));
            File.WriteAllBytes(behind, ElfImage([(Base + 0x4000, Pattern(300, 1, 0))]));

            // Plain build, firmware restarts into the chip loader.
            var chip = new ChipLoaderModel(0x479);
            string running = IdentityText(g491.Id, "old");
            Agent.Open = _ => new LinkModel(chip.Started is null ? running : IdentityText(g491.Id, "new"));
            Agent.OpenForChipLoader = _ => chip;
            Dictionary<string, object?> done = Loading.ThroughRunningFirmware(
                Report(plain, g491.Id, "G4", "new", g491),
                "COM7",
                execute: true
            );
            Equal("stm32-uart", done["loader"]);
            Equal(true, (bool)done["runningBuildVerified"]!);

            // Build behind the bootloader, starting from running firmware and from bootloader mode.
            foreach (bool inBooter in new[] { false, true })
            {
                var board = new BooterModel(g491.Id, "default");
                bool restarted = inBooter;
                Agent.Open = _ =>
                    board.Running ? new LinkModel(IdentityText(g491.Id, "new"))
                    : restarted ? board
                    : new LinkModel(running) { OnLoader = () => restarted = true };
                done = Loading.ThroughRunningFirmware(
                    Report(behind, g491.Id, "G4", "new", g491, booter: true),
                    "COM7",
                    execute: true
                );
                Equal("nilframework-booter", done["loader"]);
                Equal(true, (bool)done["runningBuildVerified"]!);
                Equal("new", board.RecordedBuild);
            }

            // A plain build for a board whose firmware restarts into the NilFramework bootloader:
            // the chip loader never answers, and the bootloader explains why.
            var waiting = new BooterModel(g491.Id, "default");
            bool left = false;
            Agent.Open = _ => left ? waiting : new LinkModel(running) { OnLoader = () => left = true };
            Agent.OpenForChipLoader = _ => new ChipLoaderModel(0x479) { Silent = true };
            Throws("now waiting in its bootloader", () =>
                Loading.ThroughRunningFirmware(Report(plain, g491.Id, "G4", "new", g491), "COM7", execute: true)
            );
            Equal(0, waiting.Erases);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }), ("bootloader install and a board put into its chip loader by hand", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        Func<Profile, string, BooterBuild> buildBefore = Loading.BuildBooter;
        try
        {
            Profile g491 = RegistryProfile("nucleo-g491re");
            Loading.Pause = _ => { };
            string booter = Path.Combine(folder, "booter.elf"),
                plain = Path.Combine(folder, "plain.elf");
            File.WriteAllBytes(booter, ElfImage([(Base, Pattern(3260, 7, 3))]));
            File.WriteAllBytes(plain, ElfImage([(Base, Pattern(300, 1, 0))]));
            int builds = 0,
                restarts = 0;
            Loading.BuildBooter = (_, _) =>
            {
                builds++;
                return new BooterBuild(booter, "v", 3260, true);
            };
            const string inBooter = """{"boardId":"nucleo-g491re","mode":"booter","revision":"default"}""";
            var chip = new ChipLoaderModel(0x479);
            Agent.OpenForChipLoader = _ => chip;
            Agent.Open = _ =>
                chip.Started is null
                    ? new LinkModel(IdentityText(g491.Id, "old")) { OnLoader = () => restarts++ }
                    : new LinkModel(inBooter);

            Dictionary<string, object?> plan = Loading.InstallBooter(
                g491,
                "COM7",
                folder,
                execute: false,
                loaderReady: false
            );
            Equal(0, builds); // A plan compiles nothing and contacts nothing.
            Equal(false, (bool)plan["executed"]!);
            Dictionary<string, object?> done = Loading.InstallBooter(
                g491,
                "COM7",
                folder,
                execute: true,
                loaderReady: false
            );
            // The image pages and the record page that follows the bootloader's own area.
            Equal("0,1,7", string.Join(",", chip.Erased.Order()));
            Equal(1, restarts);
            Equal("booter", ((JsonElement)done["runningIdentity"]!).GetProperty("mode").GetString());

            // A silent board is not touched unless a person says its chip loader is waiting.
            chip = new ChipLoaderModel(0x479);
            restarts = 0;
            Agent.Open = _ => chip.Started is null ? new LinkModel(null) : new LinkModel(inBooter);
            Throws("--bootloader-ready", () =>
                Loading.InstallBooter(g491, "COM7", folder, execute: true, loaderReady: false)
            );
            Equal(0, chip.Erased.Count);
            Loading.InstallBooter(g491, "COM7", folder, execute: true, loaderReady: true);
            Equal(3, chip.Erased.Count);

            // Another board, and a board that already runs the bootloader.
            chip = new ChipLoaderModel(0x479);
            Agent.Open = _ => new LinkModel(IdentityText("stm32h743-dev", "old"));
            Throws("nothing was erased", () =>
                Loading.InstallBooter(g491, "COM7", folder, execute: true, loaderReady: false)
            );
            Agent.Open = _ => new LinkModel(inBooter);
            Throws("does not replace itself", () =>
                Loading.InstallBooter(g491, "COM7", folder, execute: true, loaderReady: false)
            );
            Equal(0, chip.Erased.Count);

            // A plain build for a blank board whose chip loader was started by hand.
            Agent.Open = _ => new LinkModel(chip.Started is null ? null : IdentityText(g491.Id, "new"));
            done = Loading.ThroughRunningFirmware(
                Report(plain, g491.Id, "G4", "new", g491),
                "COM7",
                execute: true,
                loaderReady: true
            );
            Equal("chip type only", done["boardCheck"]);
            Equal(true, (bool)done["runningBuildVerified"]!);
            Throws("usb-dfu", () =>
                Loading.ThroughRunningFirmware(
                    Report(plain, "stm32h743-dev", "H7", "new"),
                    "COM10",
                    execute: true,
                    loaderReady: true
                )
            );
        }
        finally
        {
            Loading.BuildBooter = buildBefore;
            Directory.Delete(folder, true);
        }
    }), ("projects: board list, a created project is locked to its profile, and the connector map", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        string? cacheBefore = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
        try
        {
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", Path.Combine(folder, "cache"));
            List<Dictionary<string, object?>> boards = Registry.Selectable();
            True(boards.Count > 0 && boards.All(board => board["platform"] is string && board["chip"] is string));
            // One row per board: the newest version only.
            Equal(boards.Count, boards.Select(board => ((JsonElement)board["id"]!).GetString()).Distinct().Count());

            string destination = Path.Combine(folder, "App");
            Dictionary<string, object?> created = NewProject.Create(destination, "App", "nucleo-g491re", null, null);
            (string file, Profile locked) = Project.Load(destination);
            Equal(Path.Combine(destination, "App.csproj"), file);
            Equal("nucleo-g491re", locked.Id);
            Equal(
                CanonicalJson.Sha256(Registry.Select("nucleo-g491re").Json),
                ((Dictionary<string, object?>)((Dictionary<string, object?>)created["deviceLock"]!)["profile"]!)[
                    "sha256"
                ]
            );
            string project = File.ReadAllText(file);
            True(
                project.Contains("<NilFrameworkPlatform>STM32</NilFrameworkPlatform>")
                    && project.Contains("NilFrameworkUsbDebug")
                    && project.Contains("$(NilFrameworkRoot)/sdk/NilFramework.Native.targets")
            );
            True(File.ReadAllText(Path.Combine(destination, "nilframework.local.props")).Contains(Sdk.Root));
            // Nothing is written over existing work, into the SDK, or for a name that is not an identifier.
            Throws("new folder outside the SDK", () =>
                NewProject.Create(destination, "App", "nucleo-g491re", null, null)
            );
            Throws("new folder outside the SDK", () =>
                NewProject.Create(Path.Combine(Sdk.Root, "samples", "NewApp"), "App", "nucleo-g491re", null, null)
            );
            Throws("must be an identifier", () =>
                NewProject.Create(Path.Combine(folder, "B"), "1bad", "nucleo-g491re", null, null)
            );
            Throws("exact board/version/revision", () =>
                NewProject.Create(Path.Combine(folder, "C"), "App", "no-such-board", null, null)
            );
            True(!Directory.Exists(Path.Combine(folder, "B")) && !Directory.Exists(Path.Combine(folder, "C")));
            // The descriptor names a .csproj beside it, never a path.
            File.WriteAllText(
                Path.Combine(destination, "nilframework.project.json"),
                "{\"format\":1,\"project\":\"../Other/App.csproj\"}"
            );
            Throws("sibling .csproj", () => Project.Load(destination));
            File.WriteAllText(
                Path.Combine(destination, "nilframework.project.json"),
                "{\"format\":1,\"project\":\"App.csproj\"}"
            );
            // A cached profile is never rewritten: a changed copy is an error, not something to repair silently.
            string cachedProfile = Directory
                .EnumerateFiles(Path.Combine(folder, "cache", "profiles"), "profile.json", SearchOption.AllDirectories)
                .First();
            File.AppendAllText(cachedProfile, " ");
            Throws("Immutable profile cache has been modified", () =>
                NewProject.Create(Path.Combine(folder, "D"), "D", "nucleo-g491re", null, null)
            );
            Project.Load(destination); // Reading goes by content: added white space is not a different profile.
            File.WriteAllBytes(cachedProfile, CanonicalJson.Bytes(Registry.Select("nucleo-g491re").Json));
            // An ESP32 project names its target; an RP2350 project carries the USB agent in Debug.
            NewProject.Create(Path.Combine(folder, "E"), "E", "esp32-c6-devkitc-1-n8", null, null);
            True(
                File.ReadAllText(Path.Combine(folder, "E", "E.csproj"))
                    .Contains("<NilFrameworkEspTarget>esp32c6</NilFrameworkEspTarget>")
            );

            Dictionary<string, object?> map = Pinout.Report(locked);
            var headers = (List<Dictionary<string, object?>>)map["headers"]!;
            List<Dictionary<string, object?>> pins = headers
                .SelectMany(header => (List<Dictionary<string, object?>>)header["pins"]!)
                .ToList();
            // PA5 is the user LED: an MCU pin with the GPIO role, found on more than one header.
            Dictionary<string, object?> led = pins.First(pin => ((List<string>)pin["mcuPins"]!).Contains("PA5"));
            Equal("mcu", led["kind"]);
            True(
                ((List<string>)led["roles"]!).Contains("GPIO")
                    && ((List<int>)led["logicalPins"]!).Contains(5)
                    && ((List<string>)led["aliases"]!).Count > 0
            );
            Equal(false, (bool)map["hardwareAccessed"]!);
            Throws("no compatible connector map", () => Pinout.Report(Registry.Select("esp32-c6-devkitc-1-n8")));
            // Every contact of the six connectors, numbered from 1 on each.
            Equal(108, pins.Count);
            foreach (Dictionary<string, object?> header in headers)
                True(
                    ((List<Dictionary<string, object?>>)header["pins"]!)
                        .Select(pin => (int)pin["number"]!)
                        .SequenceEqual(Enumerable.Range(1, ((List<Dictionary<string, object?>>)header["pins"]!).Count))
                );
            Dictionary<string, object?> Contact(string connector, int number) =>
                (
                    (List<Dictionary<string, object?>>)
                        headers.First(header => ((JsonElement)header["id"]!).GetString() == connector)["pins"]!
                )[number - 1];
            Equal("3V3", Contact("CN7", 16)["signal"]);
            Equal("GND", Contact("CN7", 20)["signal"]);
            True(
                ((List<int>)Contact("CN7", 32)["logicalPins"]!).SequenceEqual([4])
                    && ((List<string>)Contact("CN7", 32)["aliases"]!).Contains("A2 (CN8-3)")
            );
            Equal("PB8", Contact("CN10", 3)["signal"]);
            Equal("PB9", Contact("CN10", 5)["signal"]);
            Equal("D0", Contact("CN9", 1)["label"]);
            Equal("D15", Contact("CN5", 10)["label"]);
            True(((List<string>)Contact("CN10", 5)["roles"]!).Contains("I2C SDA"));
            // A contact that reaches one of two MCU pins depending on solder bridges, a reserved pin, and contacts without an MCU pin.
            True(
                ((List<string>)Contact("CN8", 5)["mcuPins"]!).SequenceEqual(["PC1", "PB9"])
                    && ((List<string>)Contact("CN8", 5)["notes"]!).Any(note => note.Contains("solder-bridge"))
            );
            True(((List<string>)Contact("CN7", 13)["reserved"]!).SequenceEqual(["PA13"]));
            Equal(0, ((List<int>)Contact("CN6", 3)["logicalPins"]!).Count);
            Equal("ground", Contact("CN6", 6)["kind"]);
            // An older lock of the same hardware gets the current map and keeps its own identity.
            Profile older = Registry.Select("nucleo-g491re", "1.0.0");
            True(!older.Json.TryGetProperty("pinout", out _));
            Dictionary<string, object?> view = Pinout.Report(older);
            Equal("1.0.0", view["version"]);
            Equal("1.1.0", view["mapProfileVersion"]);
            Equal(CanonicalJson.Sha256(older.Json), view["profileSha256"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cacheBefore);
            Directory.Delete(folder, true);
        }
    }), ("registries from elsewhere: a profile is data, fetched at a pinned commit, and the cached copy is watched", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        string? cacheBefore = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
        Func<IReadOnlyList<string>, (int Code, byte[] Output, string Error)> gitBefore = Registry.Git;
        try
        {
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", Path.Combine(folder, "cache"));
            string builtin = Path.Combine(RepositoryRoot(), "boards", "registry");
            string Mutated(string board, Func<string, string> change) =>
                change(File.ReadAllText(Path.Combine(builtin, "profiles", board + ".json")));
            void Refused(string part, string text) => Throws(part, () =>
                {
                    using JsonDocument document = JsonDocument.Parse(text);
                    ProfileCheck.Check(document.RootElement);
                });
            // Every profile of the SDK's own registry passes the same check.
            foreach (string file in Directory.EnumerateFiles(Path.Combine(builtin, "profiles"), "*.json"))
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
                ProfileCheck.Check(document.RootElement);
            }
            Refused(
                "Unsupported device profile schema",
                Mutated("stm32h743-dev", text =>
                    text.Replace("\"format\":1,\"hardware\"", "\"format\":1,\"script\":\"x\",\"hardware\"")
                )
            );
            Refused(
                "Unsupported device profile schema",
                Mutated("stm32h743-dev", text =>
                    text.Replace("\"format\":1,\"hardware\"", "\"format\":true,\"hardware\"")
                )
            );
            Refused(
                "non-data tokens",
                Mutated("stm32h743-dev", text =>
                    text.Replace("\"define\":\"STM32H743xx\"", "\"define\":\"STM32H743xx;$(x)\"")
                )
            );
            Refused(
                "qualified MCU capabilities",
                Mutated("stm32h743-dev", text => text.Replace("\"cpu\":\"cortex-m7\"", "\"cpu\":\"cortex-m4\""))
            );
            Refused(
                "Conflicting fixture pins",
                Mutated("stm32h743-dev", text =>
                    text.Replace("\"gpio\":[\"PE3\",\"PE4\",\"PD10\"]", "\"gpio\":[\"PE3\",\"PE3\",\"PD10\"]")
                )
            );
            Refused(
                "Unsupported connection",
                Mutated("stm32h743-dev", text => text.Replace("\"kind\":\"stlink-swd\"", "\"kind\":\"run-script\""))
            );
            Refused(
                "Unsupported nRF54",
                Mutated("nrf54l15dk", text =>
                    text.Replace(
                        "\"hardware\":{\"sourceProfile\":\"nrf54l15dk\"}",
                        "\"hardware\":{\"sourceProfile\":\"nrf54l15dk\",\"extra\":1}"
                    )
                )
            );
            Refused(
                "RP2350 memory mismatch",
                Mutated("raspberry-pi-pico-2-1.0.0", text => text.Replace("\"ramBytes\":532480", "\"ramBytes\":532481"))
            );

            // A model of the remote repository: one commit holding the SDK's own registry.
            const string url = "https://example.org/boards/registry.git",
                commit = "0123456789abcdef0123456789abcdef01234567";
            var remote = Directory
                .EnumerateFiles(builtin, "*.json", SearchOption.AllDirectories)
                .ToDictionary(file => Path.GetRelativePath(builtin, file).Replace('\\', '/'), File.ReadAllBytes);
            var calls = new List<string>();
            Registry.Git = command =>
            {
                calls.Add(
                    command.Contains("fetch") ? "fetch"
                    : command.Contains("show") ? "show"
                    : command[0]
                );
                if (command.Contains("fetch"))
                    return command.Contains(url) && command.Contains(commit) ? (0, [], "") : (128, [], "not our ref");
                if (!command.Contains("show"))
                    return (0, [], "");
                string name = command[^1][(commit.Length + 1)..];
                return remote.TryGetValue(name, out byte[]? content)
                    ? (0, content, "")
                    : (128, [], "path does not exist");
            };
            (string source, Dictionary<string, object?> reference) = Registry.Fetch(url, commit);
            Equal("git", reference["kind"]);
            // Only the index and the files it names are taken; a file the index does not name stays behind.
            using (JsonDocument index = JsonDocument.Parse(remote["index.json"]))
                Equal(
                    index.RootElement.GetProperty("profiles").GetArrayLength() + 1,
                    Directory.EnumerateFiles(source, "*.json", SearchOption.AllDirectories).Count()
                );
            True(remote.Count > Directory.EnumerateFiles(source, "*.json", SearchOption.AllDirectories).Count());
            Equal("stm32h743-dev", Registry.Select("stm32h743-dev", source: source).Id);
            // The same catalog can live inside the framework repository. No source
            // files outside the catalog subtree are read into the data cache.
            var standaloneGit = Registry.Git;
            const string monorepoUrl = "https://example.org/NilFramework.git";
            Registry.Git = command =>
            {
                if (command.Contains("cat-file"))
                    return (128, [], "no root index");
                if (command.Contains("fetch"))
                    return (0, [], "");
                if (!command.Contains("show"))
                    return (0, [], "");
                string name = command[^1][(commit.Length + 1)..];
                const string prefix = "boards/registry/";
                return
                    name.StartsWith(prefix, StringComparison.Ordinal)
                    && remote.TryGetValue(name[prefix.Length..], out byte[]? content)
                    ? (0, content, "")
                    : (128, [], "outside catalog");
            };
            (string monorepoSource, _) = Registry.Fetch(monorepoUrl, commit);
            Equal("nucleo-g491re", Registry.Select("nucleo-g491re", source: monorepoSource).Id);
            Registry.Fetch(monorepoUrl, commit); // Also validate cached subtree data.
            Registry.Git = standaloneGit;
            // A project created from it names the registry and the commit in its lock.
            Dictionary<string, object?> created = NewProject.Create(
                Path.Combine(folder, "App"),
                "App",
                "stm32h743-dev",
                null,
                null,
                source,
                reference
            );
            Equal(
                commit,
                ((Dictionary<string, object?>)((Dictionary<string, object?>)created["deviceLock"]!)["registry"]!)[
                    "commit"
                ]
            );
            // The second time nothing is fetched; the cached copy is compared with its recorded hashes.
            calls.Clear();
            Registry.Fetch(url, commit);
            Equal(0, calls.Count);
            string cached = Directory.EnumerateFiles(Path.Combine(source, "profiles"), "*.json").First();
            File.AppendAllText(cached, " ");
            Throws("Registry cache was modified", () => Registry.Fetch(url, commit));

            // What is refused before any file is trusted.
            Throws("HTTPS Git URL", () => Registry.Fetch("http://example.org/boards/registry.git", commit));
            Throws("HTTPS Git URL", () => Registry.Fetch("https://user:secret@example.org/boards.git", commit));
            Throws("Pin a full Git commit", () => Registry.Fetch(url, "main"));
            const string other = "89abcdef0123456789abcdef0123456789abcdef";
            Registry.Git = command =>
                command.Contains("fetch") ? (0, [], "")
                : command.Contains("show")
                    ? (
                        0,
                        command[^1].EndsWith("index.json", StringComparison.Ordinal)
                            ? Encoding.UTF8.GetBytes(
                                """{"format":1,"profiles":[{"id":"x","version":"1.0.0","revision":"default","path":"../outside.json","sha256":"0000000000000000000000000000000000000000000000000000000000000000"}]}"""
                            )
                            : [],
                        ""
                    )
                : (0, [], "");
            Throws("Unsafe profile path", () => Registry.Fetch(url, other));
            // A profile whose content does not match the hash its index pins.
            const string third = "fedcba9876543210fedcba9876543210fedcba98";
            byte[] changed = Encoding.UTF8.GetBytes(
                Mutated("nrf54l15dk", text => text.Replace("\"revision\":\"default\"", "\"revision\":\"other\""))
            );
            Registry.Git = command =>
                command.Contains("show")
                    ? (
                        0,
                        command[^1].EndsWith("index.json", StringComparison.Ordinal) ? remote["index.json"] : changed,
                        ""
                    )
                    : (0, [], "");
            Throws("hash/identity mismatch", () => Registry.Fetch(url, third));
        }
        finally
        {
            Registry.Git = gitBefore;
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cacheBefore);
            Directory.Delete(folder, true);
        }
    }), ("tool preparation: only what is missing is installed, every download is checked, nothing half-done is left", () =>
    {
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        string? cacheBefore = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
        Func<IReadOnlyList<string>, int, (int Code, string Output)> runBefore = Processes.Run;
        Action<string, Stream> fetchBefore = Prepare.Fetch;
        Func<IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, (int Code, string Output)> toolBefore =
            Prepare.Run;
        Dictionary<string, string> overridesBefore = Tools.Overrides;
        try
        {
            folder = Sdk.RealPath(folder);
            Profile g491 = RegistryProfile("nucleo-g491re-1.1.0");
            // An SDK whose lock files pin archives made here.
            string sdk = Path.Combine(folder, "sdk"),
                cache = Path.Combine(folder, "cache"),
                given = Path.Combine(folder, "given");
            Directory.CreateDirectory(Path.Combine(sdk, "tooling"));
            Directory.CreateDirectory(cache);
            byte[] Zip(params (string Name, string Text)[] files)
            {
                using var memory = new MemoryStream();
                using (
                    var zip = new System.IO.Compression.ZipArchive(
                        memory,
                        System.IO.Compression.ZipArchiveMode.Create,
                        leaveOpen: true
                    )
                )
                    foreach ((string name, string text) in files)
                    {
                        using Stream entry = zip.CreateEntry(name).Open();
                        entry.Write(Encoding.UTF8.GetBytes(text));
                    }
                return memory.ToArray();
            }
            var remote = new Dictionary<string, byte[]>
            {
                ["https://example.org/arm/arm-gnu-toolchain.zip"] = Zip(
                    ("arm-gnu/bin/arm-none-eabi-gcc.exe", "gcc"),
                    ("arm-gnu/bin/arm-none-eabi-gdb.exe", "gdb")
                ),
                ["https://example.org/tools/openocd-0.12.0%2Bdev.zip"] = Zip(
                    ("openocd.exe", "openocd"),
                    ("scripts/interface/stlink.cfg", "cfg")
                ),
            };
            foreach (string wheel in new[] { "pyserial", "unicorn", "cmake", "ninja" })
                remote[$"https://example.org/wheels/{wheel}.whl"] = Encoding.UTF8.GetBytes("wheel " + wheel);
            string Sha(string url) => Hashes.Hex(SHA256.HashData(remote[url]));
            Dictionary<string, string> Record(string url) => new() { ["url"] = url, ["sha256"] = Sha(url) };
            void WriteLock(string badOpenOcdHash = "") =>
                File.WriteAllText(
                    Path.Combine(sdk, "tooling", "device-tools-lock.json"),
                    JsonSerializer.Serialize(
                        new Dictionary<string, object>
                        {
                            ["format"] = 1,
                            ["dotnet"] = Record("https://example.org/arm/arm-gnu-toolchain.zip"),
                            ["arm"] = Record("https://example.org/arm/arm-gnu-toolchain.zip"),
                            ["cmsisCommit"] = new string('c', 40),
                            ["openocd"] = new Dictionary<string, string>
                            {
                                ["url"] = "https://example.org/tools/openocd-0.12.0%2Bdev.zip",
                                ["sha256"] =
                                    badOpenOcdHash.Length > 0
                                        ? badOpenOcdHash
                                        : Sha("https://example.org/tools/openocd-0.12.0%2Bdev.zip"),
                            },
                            ["wheels"] = new[] { "pyserial", "unicorn", "cmake", "ninja" }.ToDictionary(
                                wheel => wheel,
                                wheel => Record($"https://example.org/wheels/{wheel}.whl")
                            ),
                        }
                    )
                );
            File.WriteAllText(
                Path.Combine(sdk, "tooling", "toolchain-lock.json"),
                """{"picoSdkCommit":"0000000000000000000000000000000000000000","llvm":{"version":"20.1.8","url":"https://example.org/llvm.tar.xz","archiveSha256":"00"}}"""
            );
            File.WriteAllText(
                Path.Combine(sdk, "tooling", "stm32-family-lock.json"),
                JsonSerializer.Serialize(
                    new Dictionary<string, object>
                    {
                        ["families"] = new[]
                        {
                            new Dictionary<string, object>
                            {
                                ["family"] = "G4",
                                ["hal"] = new Dictionary<string, string>
                                {
                                    ["repository"] = "vendor/hal",
                                    ["commit"] = new string('a', 40),
                                    ["directory"] = "g4-hal",
                                },
                                ["device"] = new Dictionary<string, string>
                                {
                                    ["repository"] = "vendor/device",
                                    ["commit"] = new string('b', 40),
                                    ["directory"] = "g4-device",
                                },
                            },
                        },
                    }
                )
            );
            WriteLock();
            Sdk.Root = sdk;
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cache);
            Tools.LookOnThisComputer = false;
            string Make(string relative)
            {
                string file = Path.Combine(given, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "");
                return file;
            }
            // The computer has .NET, LLVM and a Python; the Arm toolchain, CMake, Ninja, the vendor sources and OpenOCD are missing.
            Tools.Overrides = new Dictionary<string, string>
            {
                ["dotnet"] = Make("dotnet.exe"),
                ["python"] = Make("python.exe"),
                ["llvm-bin"] = Path.GetDirectoryName(Make(Path.Combine("llvm", "clang.exe")))!,
            };
            Processes.Run = (_, _) => (0, "10.0.404 20.1.8 14.2.1");

            var fetched = new List<string>();
            Action<string, Stream> serve = (url, output) =>
            {
                fetched.Add(url);
                output.Write(remote[url]);
            };
            Prepare.Fetch = serve;
            var installedPackages = new HashSet<string>();
            var steps = new List<string>();
            var heads = new Dictionary<string, string>();
            Prepare.Run = (command, environment) =>
            {
                string all = string.Join(" ", command);
                if (command.Contains("venv"))
                {
                    steps.Add("venv");
                    string python = Path.Combine(command[^1], "Scripts", "python.exe");
                    Directory.CreateDirectory(Path.GetDirectoryName(python)!);
                    File.WriteAllText(python, "");
                    return (0, "");
                }
                if (command[0] != "git" && command.Contains("-c"))
                    return (installedPackages.Any(package => all.Contains($"m.version('{package}')")) ? 0 : 1, "");
                if (command.Contains("pip"))
                {
                    string package = Encoding.UTF8.GetString(File.ReadAllBytes(command[^1]))["wheel ".Length..];
                    installedPackages.Add(package);
                    steps.Add("pip:" + package);
                    return (0, "");
                }
                if (command[0] == "git")
                {
                    True(environment is not null && environment["GIT_TERMINAL_PROMPT"] == "0"); // A source that asks for credentials is refused, not prompted for.
                    if (command.Contains("init"))
                    {
                        Directory.CreateDirectory(Path.Combine(command[^1], ".git"));
                        return (0, "");
                    }
                    string tree = command[command.ToList().IndexOf("-C") + 1];
                    if (command.Contains("rev-parse"))
                        return heads.TryGetValue(tree, out string? head)
                            ? (0, head + "\n")
                            : (128, "fatal: needed a single revision");
                    if (command.Contains("status"))
                        return (0, "");
                    if (command.Contains("fetch"))
                    {
                        steps.Add("git:" + Path.GetFileName(tree) + "@" + command[^1][..4]);
                        return (0, "");
                    }
                    if (command.Contains("checkout"))
                    {
                        heads[tree] = command[^1];
                        return (0, "");
                    }
                }
                throw new InvalidOperationException("unexpected command: " + all);
            };

            Dictionary<string, object?> result = Prepare.Tools(g491, model: false);
            Equal(
                "arm,host-python,pyserial,unicorn,cmake,ninja,openocd",
                string.Join(",", (List<string>)result["changes"]!)
            );
            Equal(
                "venv,pip:pyserial,pip:unicorn,pip:cmake,pip:ninja,git:g4-hal@aaaa,git:g4-device@bbbb,git:cmsis5@cccc",
                string.Join(",", steps)
            );
            using (JsonDocument saved = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(cache, "tools.json"))))
            {
                string Saved(string name) => saved.RootElement.GetProperty(name).GetString()!;
                True(
                    Saved("arm-toolchain")
                        .StartsWith(Path.Combine(cache, "components", "arm-"), StringComparison.Ordinal)
                        && File.Exists(Path.Combine(Saved("arm-toolchain"), "bin", "arm-none-eabi-gcc.exe"))
                );
                Equal(Path.Combine(Saved("arm-toolchain"), "bin", "arm-none-eabi-gdb.exe"), Saved("gdb"));
                Equal(Path.Combine(cache, "host-python", "Scripts", "python.exe"), Saved("python"));
                True(
                    File.Exists(Saved("openocd"))
                        && Saved("vendor-root") == Path.Combine(cache, "sources", "stm32")
                        && Saved("cmsis-core").EndsWith("cmsis5", StringComparison.Ordinal)
                );
            }
            // A release addressed as "0.12.0%2Bdev" is stored under its real name.
            True(
                Directory
                    .EnumerateFiles(
                        Path.Combine(cache, "downloads"),
                        "openocd-0.12.0+dev.zip",
                        SearchOption.AllDirectories
                    )
                    .Any()
            );

            // A second run finds everything: nothing is downloaded or installed, and the pinned source trees are left alone.
            fetched.Clear();
            steps.Clear();
            Tools.Overrides = new Dictionary<string, string> { ["python"] = Make("python.exe") };
            Equal(0, ((List<string>)Prepare.Tools(g491, model: false)["changes"]!).Count);
            Equal(0, fetched.Count + steps.Count);
            // A vendor tree that is not at its pinned commit is never overwritten.
            heads[Path.Combine(cache, "sources", "stm32", "g4-hal")] = new string('f', 40);
            Throws("differs from its pin", () => Prepare.Tools(g491, model: false));
            heads[Path.Combine(cache, "sources", "stm32", "g4-hal")] = new string('a', 40);

            // A source fetch that was interrupted is continued; a half-made tree of unknown origin is not touched.
            string hal = Path.Combine(cache, "sources", "stm32", "g4-hal");
            heads.Remove(hal);
            steps.Clear();
            Prepare.Tools(g491, model: false);
            Equal("git:g4-hal@aaaa", string.Join(",", steps));
            heads.Remove(hal);
            File.Delete(Path.Combine(hal, ".nilframework-sdk-setup.json"));
            Throws("Unknown incomplete SDK cache", () => Prepare.Tools(g491, model: false));
            heads[hal] = new string('a', 40);
            // Downloads: wrong content, an interrupted transfer, and a cached file that was changed afterwards.
            using JsonDocument wrong = JsonDocument.Parse(
                """{"url":"https://example.org/wheels/pyserial.whl","sha256":"0000000000000000000000000000000000000000000000000000000000000000"}"""
            );
            Throws("nothing was installed", () => Prepare.Download(wrong.RootElement));
            True(!Directory.EnumerateFiles(Path.Combine(cache, "downloads", "00000000000000000000"), "*.whl").Any());
            remote["https://example.org/new/tool.zip"] = Zip(("tool.exe", "tool"));
            using JsonDocument fresh = JsonDocument.Parse(
                JsonSerializer.Serialize(Record("https://example.org/new/tool.zip"))
            );
            Prepare.Fetch = (_, output) =>
            {
                output.Write(new byte[10]);
                throw new IOException("connection lost");
            };
            try
            {
                Prepare.Download(fresh.RootElement);
                throw new InvalidOperationException("an interrupted download must fail");
            }
            catch (IOException) { }
            Prepare.Fetch = serve;
            string stored = Prepare.Download(fresh.RootElement);
            True(File.ReadAllBytes(stored).AsSpan().SequenceEqual(remote["https://example.org/new/tool.zip"]));
            File.AppendAllText(stored, "x");
            Throws("Cached tool checksum mismatch", () => Prepare.Download(fresh.RootElement));
            using JsonDocument plain = JsonDocument.Parse(
                """{"url":"http://example.org/tool.zip","sha256":"0000000000000000000000000000000000000000000000000000000000000000"}"""
            );
            Throws("Invalid tool download lock", () => Prepare.Download(plain.RootElement));

            // Archives: a member that leaves the destination is refused before anything is written.
            string hostile = Path.Combine(folder, "hostile.zip"),
                target = Path.Combine(folder, "unpacked");
            File.WriteAllBytes(hostile, Zip(("../outside.txt", "x")));
            Throws("Unsafe archive member", () => Prepare.Unpack(hostile, target));
            True(!Directory.Exists(target) && !File.Exists(Path.Combine(folder, "outside.txt")));
            File.WriteAllText(hostile, "PK not a zip");
            Throws("The archive is damaged", () => Prepare.Unpack(hostile, target));
        }
        finally
        {
            Processes.Run = runBefore;
            Prepare.Fetch = fetchBefore;
            Prepare.Run = toolBefore;
            Tools.Overrides = overridesBefore;
            Tools.LookOnThisComputer = true;
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cacheBefore);
            Sdk.Root = RepositoryRoot();
            Directory.Delete(folder, true);
        }
    }), ("build: what went into it is recorded, and a change during or after the build is noticed", () =>
    {
        Sdk.Root = RepositoryRoot();
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        string? cacheBefore = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
        Func<IReadOnlyList<string>, int, (int Code, string Output)> runBefore = Processes.Run;
        Action<IReadOnlyList<string>, string> executeBefore = ProjectBuild.Execute;
        Dictionary<string, string> overridesBefore = Tools.Overrides;
        try
        {
            folder = Sdk.RealPath(folder);
            // Tools that exist as files; their versions are what the model of Processes.Run says.
            string tools = Path.Combine(folder, "tools"),
                cache = Path.Combine(folder, "cache");
            Directory.CreateDirectory(cache);
            string Make(string relative, string text = "")
            {
                string file = Path.Combine(tools, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, text);
                return file;
            }
            string dotnet = Make("dotnet.exe"),
                python = Make("python.exe"),
                clang = Make(Path.Combine("llvm", "clang.exe"), "compiler"),
                gcc = Make(Path.Combine("arm", "bin", "arm-none-eabi-gcc.exe"));
            Directory.CreateDirectory(Path.Combine(tools, "vendor"));
            Directory.CreateDirectory(Path.Combine(tools, "cmsis"));
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cache);
            Tools.Overrides = new Dictionary<string, string>
            {
                ["dotnet"] = dotnet,
                ["python"] = python,
                ["llvm-bin"] = Path.GetDirectoryName(clang)!,
                ["arm-toolchain"] = Path.Combine(tools, "arm"),
                ["vendor-root"] = Path.Combine(tools, "vendor"),
                ["cmsis-core"] = Path.Combine(tools, "cmsis"),
            };
            string versions = "10.0.404 20.1.8 14.2.1";
            Processes.Run = (_, _) => (0, versions);

            string project = Path.Combine(folder, "App"),
                output = Path.Combine(folder, "out"),
                source = Path.Combine(project, "Program.cs");
            NewProject.Create(project, "App", "nucleo-g491re", null, null);
            string shared = Make("Shared.props", "<Project/>"),
                imported = Make("Imported.targets", "<Project/>"),
                header = Make(Path.Combine("vendor", "with space.h"), "#define X 1");
            string editorState = Make("editor-state.txt", "not a build input"),
                native = Make("driver.c", "int x;");
            var commands = new List<string>();
            Action? duringBackend = null;
            bool failBackend = false;
            ProjectBuild.Execute = (command, log) =>
            {
                string all = string.Join(" ", command);
                if (all.Contains("-getProperty:MSBuildAllProjects"))
                {
                    commands.Add("evaluate");
                    File.WriteAllText(
                        log,
                        "warning MSB0000: {braces in a diagnostic}\n"
                            + JsonSerializer.Serialize(
                                new Dictionary<string, object>
                                {
                                    ["Properties"] = new Dictionary<string, string> { ["MSBuildAllProjects"] = shared },
                                    ["Items"] = new Dictionary<string, object>
                                    {
                                        ["Compile"] = new[]
                                        {
                                            new Dictionary<string, string> { ["FullPath"] = source },
                                        },
                                        ["None"] = new[]
                                        {
                                            new Dictionary<string, string> { ["FullPath"] = editorState },
                                        },
                                    },
                                }
                            )
                            + "\ntrailing diagnostic\n"
                    );
                }
                else if (
                    command.FirstOrDefault(part => part.StartsWith("-preprocess:", StringComparison.Ordinal))
                    is string preprocess
                )
                {
                    commands.Add("imports");
                    File.WriteAllText(preprocess["-preprocess:".Length..], "<!--\n" + imported + "\n-->\n<Project/>\n");
                }
                else if (all.Contains("--emit-only"))
                {
                    commands.Add("managed:" + (command.Contains("--debug-agent") ? "agent" : "plain"));
                    string aot = command[command.ToList().IndexOf("--output") + 1];
                    Directory.CreateDirectory(aot);
                    File.WriteAllText(
                        Path.Combine(aot, "build-report.json"),
                        """{"platform":"STM32","debugAgent":true,"inputFiles":{}}"""
                    );
                }
                else if (all.Contains("build-peripheral-board.py"))
                {
                    if (failBackend)
                        throw new DeviceException("vendor compiler failed");
                    commands.Add(
                        "backend:"
                            + (command.Contains("--debug-agent") ? "agent" : "plain")
                            + (command.Contains("--bootloader") ? "+bootloader" : "")
                    );
                    string built = command[command.ToList().IndexOf("--output") + 1];
                    Directory.CreateDirectory(built);
                    File.WriteAllBytes(Path.Combine(built, "firmware.elf"), ElfImage([(Base, Pattern(64, 1, 0))]));
                    File.WriteAllText(
                        Path.Combine(built, "report.json"),
                        JsonSerializer.Serialize(
                            new Dictionary<string, object> { ["nativeSources"] = new[] { native } }
                        )
                    );
                    // A compiler dependency file: a continuation line and an escaped space in a path.
                    File.WriteAllText(
                        Path.Combine(built, "driver.d"),
                        "driver.o: "
                            + native.Replace("\\", "/")
                            + " \\\n "
                            + header.Replace("\\", "/").Replace(" ", "\\ ")
                            + "\n"
                    );
                    duringBackend?.Invoke();
                }
                else
                    throw new InvalidOperationException("unexpected command: " + all);
            };

            Dictionary<string, object?> result = ProjectBuild.Run(project, output, "Debug", model: false);
            Equal("evaluate,imports,managed:agent,backend:agent", string.Join(",", commands));
            var inputs = (SortedDictionary<string, string>)result["dependencyInputs"]!;
            foreach (string expected in new[] { shared, imported, header, native, clang, gcc, dotnet })
                True(inputs.ContainsKey(expected), expected);
            True(!inputs.ContainsKey(editorState)); // A None item that is neither copied nor generated from.
            True(inputs.ContainsKey(source)); // A compiled file is recorded here too, besides the project's source inputs.
            string report = Path.Combine(output, "device-build.json");
            BuildReport verified = BuildReport.Verified(report);
            Equal("nucleo-g491re", verified.Profile.Id);
            True(
                verified.Identity is JsonElement identity && identity.GetProperty("buildId").GetString()!.Length == 64
            );
            // The local properties file points the project at this SDK and at the Python of the backends.
            string local = File.ReadAllText(Path.Combine(project, "nilframework.local.props"));
            True(
                local.Contains("<NilFrameworkRoot>" + Sdk.Root + "</NilFrameworkRoot>")
                    && local.Contains("<NilFrameworkPython>" + python + "</NilFrameworkPython>")
            );

            // Editor state inside the project does not make a build stale; a build settings file above the project does.
            Directory.CreateDirectory(Path.Combine(project, ".vscode"));
            File.WriteAllText(Path.Combine(project, ".vscode", "settings.json"), "{}");
            BuildReport.Verified(report);
            string above = Path.Combine(folder, "Directory.Build.props");
            File.WriteAllText(above, "<Project/>");
            Throws("rebuild the selected project", () => BuildReport.Verified(report));
            File.Delete(above);
            BuildReport.Verified(report);
            // A header the vendor compiler read changes after the build: the build is stale.
            File.WriteAllText(header, "#define X 2");
            Throws("SDK or backend inputs changed", () => BuildReport.Verified(report));
            File.WriteAllText(header, "#define X 1");
            BuildReport.Verified(report);

            // The source changes while the backend runs: no report that looks current is left.
            duringBackend = () => File.AppendAllText(source, "// edited during the build\n");
            Throws("changed during build", () => ProjectBuild.Run(project, output, "Debug", model: false));
            Equal("fail", ReadResult(report));
            duringBackend = null;

            // A failing backend, a missing tool, a wrong compiler version, an output folder inside the project.
            failBackend = true;
            Throws("vendor compiler failed", () => ProjectBuild.Run(project, output, "Debug", model: false));
            Equal("fail", ReadResult(report));
            failBackend = false;
            versions = "10.0.404 19.0.0 14.2.1";
            Throws("Toolchain is not ready", () => ProjectBuild.Run(project, output, "Debug", model: false));
            versions = "10.0.404 20.1.8 14.2.1";
            Throws("external build directory", () =>
                ProjectBuild.Run(project, Path.Combine(project, "out"), "Debug", model: false)
            );

            // A dependency the compiler names but that does not exist is an error, not a silently shorter list.
            string realHeader = header;
            header = Path.Combine(tools, "vendor", "missing.h");
            Throws("Backend dependency is missing", () => ProjectBuild.Run(project, output, "Debug", model: false));
            header = realHeader;
            // A project that was bound to another SDK is bound to this one before anything is built.
            File.WriteAllText(
                Path.Combine(project, "nilframework.local.props"),
                "<Project><PropertyGroup><NilFrameworkRoot>C:/old-sdk</NilFrameworkRoot></PropertyGroup></Project>"
            );
            ProjectBuild.Run(project, output, "Debug", model: false);
            True(
                File.ReadAllText(Path.Combine(project, "nilframework.local.props"))
                    .Contains("<NilFrameworkRoot>" + Sdk.Root + "</NilFrameworkRoot>")
                    && !File.ReadAllText(Path.Combine(project, "nilframework.local.props")).Contains("old-sdk")
            );
            // Release carries no agent; an unconditional NilFrameworkBootloader reaches the backend.
            commands.Clear();
            string file = Path.Combine(project, "App.csproj");
            File.WriteAllText(
                file,
                File.ReadAllText(file)
                    .Replace(
                        "</PropertyGroup>",
                        "<NilFrameworkBootloader>true</NilFrameworkBootloader></PropertyGroup>"
                    )
            );
            ProjectBuild.Run(project, Path.Combine(folder, "out-release"), "Release", model: false);
            Equal("evaluate,imports,managed:plain,backend:plain+bootloader", string.Join(",", commands));
            // The network and TLS profiles exist for ESP32-C6 boards only; a project for another board is refused, not built without them.
            File.WriteAllText(
                file,
                File.ReadAllText(file)
                    .Replace("</PropertyGroup>", "<NilFrameworkTls>true</NilFrameworkTls></PropertyGroup>")
            );
            Throws("NilFrameworkTls needs NilFrameworkNetwork", () =>
                ProjectBuild.Run(project, Path.Combine(folder, "out-tls"), "Release", model: false)
            );
            File.WriteAllText(
                file,
                File.ReadAllText(file)
                    .Replace(
                        "<NilFrameworkTls>true</NilFrameworkTls>",
                        "<NilFrameworkNetwork>true</NilFrameworkNetwork>"
                    )
            );
            Throws("ESP32-C6 boards only", () =>
                ProjectBuild.Run(project, Path.Combine(folder, "out-network"), "Release", model: false)
            );

            // A CPU model of the RISC-V board needs the RISC-V compiler and not the Arm one.
            Tools.LookOnThisComputer = false;
            var modelCheck = Toolset.Doctor(Registry.Select("esp32-c6-devkitc-1-n8"), Toolset.Discover(), model: true);
            True(((List<string>)modelCheck["missing"]!).SequenceEqual(["riscv-gcc"]));
            Tools.LookOnThisComputer = true;
            Dictionary<string, object?> doctor = Toolset.Doctor(
                Registry.Select("raspberry-pi-pico-2"),
                Toolset.Discover(),
                model: false
            );
            True(((List<string>)doctor["missing"]!).Contains("pico-sdk") || Tools.Find("pico-sdk") is not null);
            static string ReadResult(string path)
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
                return document.RootElement.GetProperty("result").GetString()!;
            }
        }
        finally
        {
            Processes.Run = runBefore;
            ProjectBuild.Execute = executeBefore;
            Tools.Overrides = overridesBefore;
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cacheBefore);
            Directory.Delete(folder, true);
        }
    }), ("a build report is refused once anything it depends on changed", () =>
    {
        string folder = Directory.CreateTempSubdirectory("nf-device-").FullName;
        string? cacheBefore = Environment.GetEnvironmentVariable("NILFRAMEWORK_CACHE");
        try
        {
            // A small SDK with a manifest, a project locked to a profile, and a build report for it.
            string sdk = Path.Combine(folder, "sdk"),
                project = Path.Combine(folder, "app");
            Directory.CreateDirectory(Path.Combine(sdk, "tooling"));
            Directory.CreateDirectory(project);
            File.WriteAllText(Path.Combine(sdk, "tooling", "toolchain-lock.json"), "{}");
            File.WriteAllText(
                Path.Combine(sdk, "sdk-manifest.json"),
                "{\"format\":1,\"files\":{\"tooling/toolchain-lock.json\":\"x\"}}"
            );
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", Path.Combine(folder, "cache"));
            Sdk.Root = sdk;
            // A complete profile: the lock is resolved through the same validation as any other profile.
            using JsonDocument profile = JsonDocument.Parse(
                """{"format":1,"id":"board","version":"1.0.0","revision":"default","platform":"NRF54L15","chip":"nRF54L15","memory":{"flashBytes":1560576,"ramBytes":262144},"hardware":{"sourceProfile":"nrf54l15dk"},"build":{"backend":"nrf54l15","sourceProfile":"board"},"connections":[{"kind":"jlink-swd"}]}"""
            );
            string digest = CanonicalJson.Sha256(profile.RootElement);
            Directory.CreateDirectory(Path.Combine(folder, "cache", "profiles", digest));
            File.WriteAllBytes(
                Path.Combine(folder, "cache", "profiles", digest, "profile.json"),
                CanonicalJson.Bytes(profile.RootElement)
            );
            string lockText =
                "{\"format\":1,\"profile\":{\"id\":\"board\",\"version\":\"1.0.0\",\"revision\":\"default\",\"sha256\":\""
                + digest
                + "\"},\"registry\":{\"kind\":\"builtin\"},\"runtimeAbi\":5}";
            File.WriteAllText(Path.Combine(project, "nilframework.device.json"), lockText);
            string csproj = Path.Combine(project, "App.csproj"),
                source = Path.Combine(project, "Program.cs"),
                artifact = Path.Combine(folder, "firmware.elf"),
                tool = Path.Combine(folder, "tool.bin");
            File.WriteAllText(csproj, "<Project/>");
            File.WriteAllText(source, "class P{}");
            File.WriteAllText(tool, "tool");
            File.WriteAllBytes(artifact, ElfImage([(Base, Pattern(64, 1, 0))]));
            string file = Path.Combine(folder, "device-build.json");
            void Save() =>
                File.WriteAllText(
                    file,
                    JsonSerializer.Serialize(
                        new Dictionary<string, object?>
                        {
                            ["format"] = 1,
                            ["result"] = "pass",
                            ["runtimeAbi"] = 5,
                            ["model"] = false,
                            ["project"] = csproj,
                            ["sdkIdentity"] = Sdk.Identity(),
                            ["dependencyInputs"] = new Dictionary<string, string> { [tool] = Hashes.File(tool) },
                            ["profileLock"] = JsonDocument.Parse(lockText).RootElement,
                            ["profileHash"] = digest,
                            ["sourceInputs"] = BuildReport.SourceInputs(Sdk.RealPath(csproj)),
                            ["artifact"] = artifact,
                            ["artifactSha256"] = Hashes.File(artifact),
                            ["assets"] = new Dictionary<string, string> { [artifact] = Hashes.File(artifact) },
                        }
                    )
                );
            Save();
            Equal("nRF54L15", BuildReport.Verified(file).Profile.Chip);

            File.WriteAllText(source, "class P{int x;}");
            Throws("rebuild the selected project", () => BuildReport.Verified(file));
            Save();
            File.WriteAllText(Path.Combine(project, "notes.tmp"), "editor scratch"); // Ignored kinds of files do not make a build stale.
            BuildReport.Verified(file);
            File.WriteAllText(tool, "another tool");
            Throws("SDK or backend inputs changed", () => BuildReport.Verified(file));
            Save();
            File.WriteAllText(Path.Combine(sdk, "tooling", "toolchain-lock.json"), "{ }");
            Throws("SDK or backend inputs changed", () => BuildReport.Verified(file));
            Save();
            File.AppendAllText(artifact, "x");
            Throws("artifact hash mismatch", () => BuildReport.Verified(file));
        }
        finally
        {
            Environment.SetEnvironmentVariable("NILFRAMEWORK_CACHE", cacheBefore);
            Directory.Delete(folder, true);
        }
    }) };

int failed = 0;
foreach ((string name, Action body) in tests)
{
    try
    {
        body();
        Console.WriteLine("ok    " + name);
    }
    catch (Exception error)
    {
        failed++;
        Console.WriteLine("FAIL  " + name + ": " + error.Message);
    }
}
Console.WriteLine(
    failed == 0
        ? $"PASS {tests.Count} device tool tests (protocol models; no hardware)"
        : $"FAILED {failed} of {tests.Count}"
);
return failed == 0 ? 0 : 1;

static void True(
    bool condition,
    [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? text = null
)
{
    if (!condition)
        throw new InvalidOperationException("expected " + text);
}
static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"expected <{expected}>, got <{actual}>");
}
static void Throws(string part, Action body)
{
    try
    {
        body();
    }
    catch (DeviceException error) when (error.Message.Contains(part, StringComparison.Ordinal))
    {
        return;
    }
    throw new InvalidOperationException("expected an error containing: " + part);
}
static string IdentityText(string board, string build) =>
    "{\"boardId\":\""
    + board
    + "\",\"buildId\":\""
    + build
    + "\",\"format\":1,\"profileHash\":\"h\",\"revision\":\"default\",\"runtimeAbi\":5}";
static BuildReport Report(
    string artifact,
    string board,
    string family,
    string build,
    Profile? registered = null,
    bool booter = false
)
{
    using JsonDocument profile = JsonDocument.Parse(
        "{\"id\":\""
            + board
            + "\",\"platform\":\"STM32\",\"chip\":\"X\",\"memory\":{\"flashBytes\":2097152,\"ramBytes\":1},\"hardware\":{\"family\":\""
            + family
            + "\"}}"
    );
    using JsonDocument report = JsonDocument.Parse(
        JsonSerializer.Serialize(
            new Dictionary<string, object?>
            {
                ["artifact"] = artifact,
                ["model"] = false,
                ["configuration"] = "Debug",
                ["identity"] = JsonDocument.Parse(IdentityText(board, build)).RootElement,
                ["backendReport"] = new Dictionary<string, object?>
                {
                    ["bootloader"] = booter ? new Dictionary<string, object?> { ["appBase"] = 0x08004000 } : null,
                },
            }
        )
    );
    return new BuildReport
    {
        Json = report.RootElement.Clone(),
        Profile = registered ?? new Profile(profile.RootElement.Clone()),
    };
}
static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
    Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
static Profile RegistryProfile(string board)
{
    using JsonDocument profile = JsonDocument.Parse(
        File.ReadAllBytes(Path.Combine(RepositoryRoot(), "boards", "registry", "profiles", board + ".json"))
    );
    return new Profile(profile.RootElement.Clone());
}
static string Checksum(string text) => (Encoding.ASCII.GetBytes(text).Sum(b => b) & 255).ToString("x2");
static byte[] Pattern(int count, int step, int start) =>
    Enumerable.Range(0, count).Select(i => (byte)(i * step + start)).ToArray();

// A minimal ELF32 image with one loadable segment per entry.
static byte[] ElfImage((uint Address, byte[] Data)[] segments)
{
    int headers = 52 + 32 * segments.Length;
    var image = new byte[headers + segments.Sum(s => s.Data.Length)];
    new byte[] { 0x7f, (byte)'E', (byte)'L', (byte)'F', 1, 1, 1 }.CopyTo(image, 0);
    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(28), 52);
    BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(42), 32);
    BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(44), (ushort)segments.Length);
    int offset = headers;
    for (int index = 0; index < segments.Length; index++)
    {
        Span<byte> header = image.AsSpan(52 + 32 * index, 32);
        BinaryPrimitives.WriteUInt32LittleEndian(header, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], (uint)offset);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], segments[index].Address);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], segments[index].Address);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], (uint)segments[index].Data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], (uint)segments[index].Data.Length);
        segments[index].Data.CopyTo(image, offset);
        offset += segments[index].Data.Length;
    }
    return image;
}

/// <summary>Loader side: state machine, address pointer, sectors, bits that only clear on a write.</summary>
internal sealed class LoaderModel : IDfuDevice
{
    private const uint Base = 0x08000000;
    private readonly List<Sector> sectors;
    private (ushort Block, byte[] Data)? pending;
    private bool leaving;
    private uint pointer = Base;
    private readonly HashSet<long> written = [];

    public LoaderModel(string layout, int block = 2048)
    {
        sectors = Dfu.ParseLayout(layout);
        Flash = new byte[sectors.Sum(s => (long)s.Bytes)];
        Block = block;
    }

    public int Block { get; }
    public byte[] Flash { get; }
    public byte State { get; set; } = Dfu.Idle;
    public byte StatusCode { get; set; }
    public List<uint> Erased { get; } = [];
    public uint? Left { get; private set; }

    /// <summary>With a word size (H7), a Flash word written since its erase cannot be written again.</summary>
    public int Word { get; init; }
    public int? Stuck { get; init; }
    public bool FailErase { get; init; }
    public int Requests { get; private set; }

    public void ControlOut(byte request, ushort value, ReadOnlySpan<byte> data)
    {
        Requests++;
        if (request == Dfu.ClearStatus)
        {
            if (State == Dfu.Error)
            {
                State = Dfu.Idle;
                StatusCode = 0;
            }
            return;
        }
        if (request == Dfu.Abort)
        {
            State = Dfu.Idle;
            return;
        }
        if (request != Dfu.Download)
            throw new InvalidOperationException("unexpected request");
        if (State is not (Dfu.Idle or Dfu.DownloadIdle))
        {
            Fail(15);
            return;
        }
        if (data.Length == 0)
        {
            leaving = true;
            State = Dfu.ManifestSync;
            return;
        }
        pending = (value, data.ToArray());
        State = Dfu.DownloadSync;
    }

    public byte[] ControlIn(byte request, ushort value, int length)
    {
        Requests++;
        if (request == Dfu.Upload)
        {
            if (State is not (Dfu.Idle or Dfu.UploadIdle) || value < 2)
            {
                Fail(15);
                return [];
            }
            long start = pointer - Base + (long)(value - 2) * Block;
            State = Dfu.UploadIdle;
            return Flash.AsSpan((int)start, length).ToArray();
        }
        if (request != Dfu.GetStatus)
            throw new InvalidOperationException("unexpected request");
        if (State == Dfu.DownloadSync)
        {
            State = Dfu.DownloadBusy;
            return Reply(50);
        }
        if (State == Dfu.DownloadBusy)
        {
            Execute();
            return Reply(0);
        }
        if (State == Dfu.ManifestSync && leaving)
        {
            Left = pointer;
            throw new IOException("device left the bus");
        }
        return Reply(0);
    }

    private byte[] Reply(int poll) => [StatusCode, (byte)poll, (byte)(poll >> 8), (byte)(poll >> 16), State, 0];

    private void Fail(byte status)
    {
        State = Dfu.Error;
        StatusCode = status;
    }

    private void Execute()
    {
        (ushort block, byte[] data) = pending!.Value;
        State = Dfu.DownloadIdle;
        if (block == 0)
        {
            if (data.Length != 5)
            {
                Fail(3);
                return;
            }
            uint address = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(1));
            Sector? sector = sectors.FirstOrDefault(s => s.Address <= address && address < (ulong)s.Address + s.Bytes);
            if (data[0] == 0x21)
            {
                if (sector is null)
                {
                    Fail(8);
                    return;
                }
                pointer = address;
            }
            else if (data[0] == 0x41)
            {
                if (sector is null || FailErase)
                {
                    Fail(4);
                    return;
                }
                Erased.Add(sector.Address);
                Flash.AsSpan((int)(sector.Address - Base), (int)sector.Bytes).Fill(0xff);
                if (Word > 0)
                    written.RemoveWhere(w =>
                        w * Word >= sector.Address - Base && w * Word < sector.Address - Base + sector.Bytes
                    );
            }
            else
                Fail(3);
            return;
        }
        long start = pointer - Base + (long)(block - 2) * Block;
        // A real H7 loader does not fail cleanly on an oversized block: its replies turn to garbage.
        if (start < 0 || start + data.Length > Flash.Length || data.Length > Block)
        {
            Fail(8);
            return;
        }
        if (Word > 0)
        {
            var touched = Enumerable.Range(0, data.Length).Select(i => (start + i) / Word).ToHashSet();
            if (touched.Overlaps(written))
            {
                Fail(3);
                return;
            }
            written.UnionWith(touched);
        }
        for (int index = 0; index < data.Length; index++)
        {
            Flash[start + index] &= data[index];
            if (Stuck == start + index)
                Flash[start + index] ^= 1;
        }
    }
}

/// <summary>Firmware side of the agent link: answers the identity query, the detach and the loader restart.</summary>
internal sealed class LinkModel(string? identity) : IAgentLink
{
    private readonly Queue<byte> replies = new();
    private readonly StringBuilder sent = new();
    public string Sent => sent.ToString();
    public bool Corrupt { get; init; }
    public bool RefuseLoader { get; init; }
    public Action? OnLoader { get; init; }

    public void Write(ReadOnlySpan<byte> data)
    {
        string text = Encoding.ASCII.GetString(data);
        sent.Append(text);
        if (identity is null)
            return;
        if (text.StartsWith("$qNilFrameworkInfo#", StringComparison.Ordinal))
            Queue(Convert.ToHexString(Encoding.UTF8.GetBytes(identity)).ToLowerInvariant());
        else if (text.StartsWith("$qRcmd,", StringComparison.Ordinal))
        {
            Queue(RefuseLoader ? "E01" : "OK");
            if (!RefuseLoader)
                OnLoader?.Invoke();
        }
        else if (text.StartsWith("$D#", StringComparison.Ordinal))
            Queue("OK");
    }

    private void Queue(string body)
    {
        int sum = Encoding.ASCII.GetBytes(body).Sum(b => b) & 255;
        if (Corrupt)
            sum ^= 1;
        foreach (byte value in Encoding.ASCII.GetBytes("+$" + body + "#" + sum.ToString("x2")))
            replies.Enqueue(value);
    }

    public int ReadByte() => replies.Count > 0 ? replies.Dequeue() : -1;

    public void DiscardInput() => replies.Clear();

    public void Dispose() { }
}

internal sealed class Nothing : IDisposable
{
    public void Dispose() { }
}

/// <summary>The serial loader in a chip's system memory: commands, pages or sectors, words written once on G4.</summary>
internal sealed class ChipLoaderModel(int product) : IAgentLink
{
    private const uint Base = 0x08000000;
    private readonly Queue<byte> replies = new();
    private readonly ChipLoaderInfo chip = UartLoader.Chips[product];
    private readonly HashSet<long> writtenWords = [];
    private int command = -1,
        step;
    private uint address;
    private bool synchronized;

    public byte[] Flash { get; } = new byte[1024 * 1024];
    public byte[] Ram { get; } = new byte[64];
    public List<int> Erased { get; } = [];
    public int Writes { get; private set; }
    public uint? Started { get; private set; }
    public bool Silent { get; init; }

    public void Write(ReadOnlySpan<byte> data)
    {
        if (Silent)
            return;
        if (command < 0)
        {
            if (data.Length == 1 && data[0] == 0x7f)
            {
                replies.Enqueue(synchronized ? (byte)0x1f : (byte)0x79);
                synchronized = true;
                return;
            }
            if (data.Length != 2 || (data[0] ^ data[1]) != 0xff)
            {
                replies.Enqueue(0x1f);
                return;
            }
            replies.Enqueue(0x79);
            if (data[0] == 0x02)
            {
                foreach (byte value in new byte[] { 1, (byte)(product >> 8), (byte)product, 0x79 })
                    replies.Enqueue(value);
                return;
            }
            command = data[0];
            step = 0;
            return;
        }
        if (command is 0x11 or 0x31 or 0x21 && step == 0)
        {
            address = (uint)(data[0] << 24 | data[1] << 16 | data[2] << 8 | data[3]);
            replies.Enqueue(0x79);
            if (command == 0x21)
            {
                Started = address;
                command = -1;
            }
            else
                step = 1;
            return;
        }
        if (command == 0x11)
        {
            replies.Enqueue(0x79);
            for (int index = 0; index <= data[0]; index++)
                replies.Enqueue(Memory(address + (uint)index)[0]);
        }
        else if (command == 0x31)
        {
            Writes++;
            int count = data[0] + 1;
            for (int index = 0; index < count; index++)
            {
                uint at = address + (uint)index;
                if (at >= 0x20000000)
                {
                    Ram[(at - chip.RamStub) % (uint)Ram.Length] = data[1 + index];
                    continue;
                }
                // A G4 Flash word takes one write after an erase.
                if (chip.Family == "G4" && index % 8 == 0 && !writtenWords.Add((at - Base) / 8))
                {
                    replies.Enqueue(0x1f);
                    command = -1;
                    return;
                }
                Flash[at - Base] &= data[1 + index];
            }
            replies.Enqueue(0x79);
        }
        else if (command == 0x44)
        {
            int count = (data[0] << 8 | data[1]) + 1;
            List<(uint Address, uint Bytes, int Code)> units = UartLoader.EraseUnits(chip, (uint)Flash.Length);
            for (int index = 0; index < count; index++)
            {
                int code = data[2 + 2 * index] << 8 | data[3 + 2 * index];
                (uint start, uint bytes, _) = units[code];
                Erased.Add(code);
                Flash.AsSpan((int)(start - Base), (int)bytes).Fill(0xff);
                writtenWords.RemoveWhere(word => word * 8 >= start - Base && word * 8 < start - Base + bytes);
            }
            replies.Enqueue(0x79);
        }
        command = -1;
    }

    private Span<byte> Memory(uint at) =>
        at >= 0x20000000
            ? Ram.AsSpan((int)((at - chip.RamStub) % (uint)Ram.Length), 1)
            : Flash.AsSpan((int)(at - Base), 1);

    public int ReadByte() => replies.Count > 0 ? replies.Dequeue() : -1;

    public void DiscardInput() => replies.Clear();

    public void Dispose() { }
}

/// <summary>The NilFramework bootloader as the host sees it: identity, erase, write, checksum, record, start.</summary>
internal sealed class BooterModel(string boardId, string revision) : IAgentLink
{
    private const uint AppBase = 0x08004000;
    private readonly Queue<byte> replies = new();
    public byte[] Flash { get; } = Enumerable.Repeat((byte)0, 64 * 1024).ToArray();
    public string? RecordedBuild { get; private set; }
    public bool Running { get; private set; }
    public int Erases { get; private set; }
    public bool CorruptWrite { get; init; }

    public void Write(ReadOnlySpan<byte> data)
    {
        // One packet per call: "$" escaped body "#" checksum.
        var body = new List<byte>();
        for (int index = 1; index < data.Length - 3; index++)
            body.Add(data[index] == 0x7d ? (byte)(data[++index] ^ 0x20) : data[index]);
        string text = Encoding.Latin1.GetString(body.ToArray());
        string reply;
        if (text == "qNilFrameworkInfo")
            reply = Convert
                .ToHexString(
                    Encoding.UTF8.GetBytes(
                        "{\"format\":1,\"mode\":\"booter\",\"protocol\":1,\"boardId\":\""
                            + boardId
                            + "\",\"revision\":\""
                            + revision
                            + "\",\"chip\":1145,\"appBase\":134234112,\"flashEnd\":134742016,\"pageBytes\":2048,\"app\":\""
                            + (RecordedBuild is null ? "none" : "valid")
                            + "\",\"buildId\":\""
                            + RecordedBuild
                            + "\"}"
                    )
                )
                .ToLowerInvariant();
        else if (text.StartsWith("vFlashErase:", StringComparison.Ordinal))
        {
            string[] parts = text[12..].Split(',');
            uint start = Convert.ToUInt32(parts[0], 16),
                length = Convert.ToUInt32(parts[1], 16);
            Flash.AsSpan((int)(start - AppBase), (int)length).Fill(0xff);
            RecordedBuild = null;
            Erases++;
            reply = "OK";
        }
        else if (text.StartsWith("vFlashWrite:", StringComparison.Ordinal))
        {
            int colon = text.IndexOf(':', 12);
            uint start = Convert.ToUInt32(text[12..colon], 16);
            byte[] bytes = body.Skip(colon + 1).ToArray();
            if (start % 8 != 0 || bytes.Length % 8 != 0)
                reply = "E01";
            else
            {
                for (int index = 0; index < bytes.Length; index++)
                    Flash[start - AppBase + index] &= bytes[index];
                if (CorruptWrite)
                    Flash[start - AppBase] ^= 1;
                reply = "OK";
            }
        }
        else if (text.StartsWith("qCRC:", StringComparison.Ordinal))
        {
            string[] parts = text[5..].Split(',');
            reply =
                "C"
                + Booter
                    .Crc32(Flash.AsSpan((int)(Convert.ToUInt32(parts[0], 16) - AppBase), Convert.ToInt32(parts[1], 16)))
                    .ToString("x8");
        }
        else if (text.StartsWith("vNfCommit:", StringComparison.Ordinal))
        {
            RecordedBuild = text.Split(',')[2];
            reply = "OK";
        }
        else if (text == "vNfRun")
        {
            Running = RecordedBuild is not null;
            reply = Running ? "OK" : "E02";
        }
        else if (text == "D")
            reply = "OK";
        else
            reply = "";
        int sum = Encoding.ASCII.GetBytes(reply).Sum(b => b) & 255;
        foreach (byte value in Encoding.ASCII.GetBytes("+$" + reply + "#" + sum.ToString("x2")))
            replies.Enqueue(value);
    }

    public int ReadByte() => replies.Count > 0 ? replies.Dequeue() : -1;

    public void DiscardInput() => replies.Clear();

    public void Dispose() { }
}
