using System.Buffers.Binary;

namespace NilFramework.Device;

/// <summary>What the serial chip loader knows about a chip family member, by the product ID it reports.</summary>
internal sealed record ChipLoaderInfo(string Family, string[] Names, int PageBytes, int[]? Sectors, uint RamStub);

internal sealed record UartLoadResult(int ProductId, string Family, int ErasedPages, int Bytes, bool Started);

/// <summary>
/// STM32 system-memory UART bootloader client (ST AN3155). The link is 8 data bits, even
/// parity, one stop bit. No probe and no vendor tool.
/// </summary>
internal sealed class UartLoader(IAgentLink link, double seconds = 2)
{
    private const byte Ack = 0x79,
        Nack = 0x1f;

    public static readonly Dictionary<int, ChipLoaderInfo> Chips = new()
    {
        [0x479] = new("G4", ["G491", "G4A1"], 2048, null, 0x20008000),
        [0x468] = new("G4", ["G431", "G441"], 2048, null, 0x20004000),
        [0x469] = new("G4", ["G471", "G473", "G474", "G483", "G484"], 2048, null, 0x20008000),
        // Sector layout of the 1 MiB parts; the erase command takes sector numbers.
        [0x413] = new(
            "F4",
            ["F405", "F407", "F415", "F417"],
            0,
            [16384, 16384, 16384, 16384, 65536, 131072, 131072, 131072, 131072, 131072, 131072, 131072],
            0x20004000
        ),
    };

    /// <summary>The product ID the loader of this chip reports.</summary>
    public static int ProductOf(string chip)
    {
        foreach ((int product, ChipLoaderInfo info) in Chips)
            if (info.Names.Any(name => chip.StartsWith(name, StringComparison.OrdinalIgnoreCase)))
                return product;
        throw new DeviceException("Loading over a serial port is not available for " + chip);
    }

    /// <summary>(address, bytes, erase code) of every erasable unit of the chip's Flash.</summary>
    public static List<(uint Address, uint Bytes, int Code)> EraseUnits(ChipLoaderInfo chip, uint flashBytes)
    {
        var units = new List<(uint, uint, int)>();
        if (chip.PageBytes > 0)
        {
            for (int index = 0; index < flashBytes / chip.PageBytes; index++)
                units.Add((Elf.FlashBase + (uint)(index * chip.PageBytes), (uint)chip.PageBytes, index));
            return units;
        }
        uint address = Elf.FlashBase;
        for (
            int index = 0;
            index < chip.Sectors!.Length && address - Elf.FlashBase + chip.Sectors[index] <= flashBytes;
            index++
        )
        {
            units.Add((address, (uint)chip.Sectors[index], index));
            address += (uint)chip.Sectors[index];
        }
        return units;
    }

    private byte[] Read(int count, string what)
    {
        byte[] data = new byte[count];
        long deadline = Environment.TickCount64 + (long)(seconds * 1000);
        for (int done = 0; done < count; )
        {
            int value = link.ReadByte();
            if (value >= 0)
                data[done++] = (byte)value;
            else if (Environment.TickCount64 > deadline)
                throw new DeviceException("Bootloader timeout while reading " + what);
        }
        return data;
    }

    private void Acknowledged(string what)
    {
        byte reply = Read(1, what + " acknowledgement")[0];
        if (reply == Nack)
            throw new DeviceException("Bootloader rejected " + what);
        if (reply != Ack)
            throw new DeviceException($"Unexpected bootloader reply to {what}: 0x{reply:x2}");
    }

    private static byte Xor(ReadOnlySpan<byte> data)
    {
        byte value = 0;
        foreach (byte item in data)
            value ^= item;
        return value;
    }

    private void Command(byte code, string what)
    {
        link.Write([code, (byte)(code ^ 0xff)]);
        Acknowledged(what);
    }

    private void Address(uint address, string what)
    {
        Span<byte> raw = stackalloc byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(raw, address);
        raw[4] = Xor(raw[..4]);
        link.Write(raw);
        Acknowledged(what + " address");
    }

    /// <summary>
    /// Autobaud byte. An already synchronized bootloader takes it as half a command and stays
    /// silent; a second byte completes an invalid command, which it rejects. Either answer
    /// proves a live bootloader.
    /// </summary>
    public void Connect()
    {
        int reply = -1;
        for (int attempt = 0; attempt < 2 && reply < 0; attempt++)
        {
            link.Write([0x7f]);
            long deadline = Environment.TickCount64 + (long)(seconds * 1000);
            while (reply < 0 && Environment.TickCount64 < deadline)
                reply = link.ReadByte();
        }
        if (reply < 0)
            throw new DeviceException("Bootloader timeout: no answer to synchronization");
        if (reply is not (Ack or Nack))
            throw new DeviceException($"No STM32 bootloader answered: 0x{reply:x2}");
    }

    public int ProductId()
    {
        Command(0x02, "Get ID");
        if (Read(1, "ID length")[0] + 1 != 2)
            throw new DeviceException("Unsupported bootloader ID length");
        int value = BinaryPrimitives.ReadUInt16BigEndian(Read(2, "ID"));
        Acknowledged("Get ID end");
        return value;
    }

    public byte[] ReadMemory(uint address, int count)
    {
        byte[] result = new byte[count];
        for (int done = 0; done < count; )
        {
            int part = Math.Min(count - done, 256);
            Command(0x11, "Read Memory");
            Address(address + (uint)done, "read");
            link.Write([(byte)(part - 1), (byte)((part - 1) ^ 0xff)]);
            Acknowledged("read length");
            Read(part, "memory").CopyTo(result, done);
            done += part;
        }
        return result;
    }

    public void WriteMemory(uint address, ReadOnlySpan<byte> data)
    {
        if (address % 4 != 0)
            throw new DeviceException("Write address must be word aligned");
        byte[] padded = new byte[(data.Length + 3) / 4 * 4];
        Array.Fill(padded, (byte)0xff);
        data.CopyTo(padded);
        for (int offset = 0; offset < padded.Length; offset += 256)
        {
            int part = Math.Min(256, padded.Length - offset);
            Command(0x31, "Write Memory");
            Address(address + (uint)offset, "write");
            byte[] frame = new byte[part + 2];
            frame[0] = (byte)(part - 1);
            padded.AsSpan(offset, part).CopyTo(frame.AsSpan(1));
            frame[^1] = Xor(frame.AsSpan(0, part + 1));
            link.Write(frame);
            Acknowledged("write data");
        }
    }

    public void ErasePages(IReadOnlyList<int> pages)
    {
        if (pages.Count == 0 || pages.Count > 512 || pages.Any(page => page is < 0 or >= 0xfff0))
            throw new DeviceException("Invalid erase page list");
        Command(0x44, "Extended Erase");
        byte[] frame = new byte[2 + 2 * pages.Count + 1];
        BinaryPrimitives.WriteUInt16BigEndian(frame, (ushort)(pages.Count - 1));
        for (int index = 0; index < pages.Count; index++)
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2 + 2 * index), (ushort)pages[index]);
        frame[^1] = Xor(frame.AsSpan(0, frame.Length - 1));
        link.Write(frame);
        // A mass of pages takes longer than one read timeout.
        double normal = seconds;
        seconds = Math.Max(seconds, 20);
        try
        {
            Acknowledged("erase");
        }
        finally
        {
            seconds = normal;
        }
    }

    public void Go(uint address)
    {
        Command(0x21, "Go");
        Address(address, "go");
    }

    /// <summary>
    /// Vector pair plus Thumb code that requests a system reset. The loader's Go command enters
    /// an image without a reset, with the loader's clock, vector table and peripheral state
    /// still in place; a reset from RAM starts the written firmware exactly as power-on would.
    /// </summary>
    public static byte[] ResetStub(uint address)
    {
        byte[] stub = new byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(stub, address + 0x200);
        BinaryPrimitives.WriteUInt32LittleEndian(stub.AsSpan(4), (address + 8) | 1);
        Convert.FromHexString("014802490160fee7").CopyTo(stub, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(stub.AsSpan(16), 0xe000ed0c);
        BinaryPrimitives.WriteUInt32LittleEndian(stub.AsSpan(20), 0x05fa0004);
        return stub;
    }

    /// <summary>
    /// Identify, erase the touched pages, write, read back and optionally start. Nothing is
    /// erased unless the bootloader reports exactly the expected product.
    /// </summary>
    public static UartLoadResult Program(
        IAgentLink link,
        byte[] image,
        int expectedProduct,
        uint flashBytes,
        bool run = true,
        IReadOnlyList<uint>? eraseAlso = null
    )
    {
        if (!Chips.TryGetValue(expectedProduct, out ChipLoaderInfo? chip))
            throw new DeviceException("UART loading is not implemented for this chip family yet");
        List<Segment> segments = Elf.Segments(image, Elf.FlashBase, flashBytes);
        var loader = new UartLoader(link);
        loader.Connect();
        int product = loader.ProductId();
        if (product != expectedProduct)
            throw new DeviceException(
                $"Connected chip 0x{product:x3} differs from the project chip 0x{expectedProduct:x3}; nothing was erased or written"
            );
        List<(uint Address, uint Length)> wanted =
        [
            .. segments.Select(s => (s.Address, (uint)s.Data.Length)),
            .. (eraseAlso ?? []).Select(a => (a, 1u)),
        ];
        // An extra address may lie past the area the image is allowed to use (the bootloader's record page does).
        uint reach =
            Math.Max(
                flashBytes,
                (eraseAlso ?? []).Select(address => address - Elf.FlashBase + 1).DefaultIfEmpty(0u).Max()
            ) + (uint)chip.PageBytes;
        List<int> pages = EraseUnits(chip, reach)
            .Where(unit =>
                wanted.Any(w =>
                    w.Address < (ulong)unit.Address + unit.Bytes && unit.Address < (ulong)w.Address + w.Length
                )
            )
            .Select(unit => unit.Code)
            .ToList();
        for (int start = 0; start < pages.Count; start += 64)
            loader.ErasePages(pages.Skip(start).Take(64).ToList());
        foreach (Segment part in Elf.FlashRuns(segments, 8))
            loader.WriteMemory(part.Address, part.Data);
        foreach (Segment segment in segments)
            if (!loader.ReadMemory(segment.Address, segment.Data.Length).AsSpan().SequenceEqual(segment.Data))
                throw new DeviceException(
                    $"Readback differs at 0x{segment.Address:x8}; the device does not hold the built image"
                );
        if (run)
        {
            loader.WriteMemory(chip.RamStub, ResetStub(chip.RamStub));
            loader.Go(chip.RamStub);
        }
        return new UartLoadResult(product, chip.Family, pages.Count, segments.Sum(s => s.Data.Length), run);
    }
}
