using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>What the loader client needs from a device: class requests to its DFU interface.</summary>
internal interface IDfuDevice
{
    /// <summary>Transfer size the loader declares. Block n is stored at the address pointer + (n - 2) * this size.</summary>
    int Block { get; }
    void ControlOut(byte request, ushort value, ReadOnlySpan<byte> data);
    byte[] ControlIn(byte request, ushort value, int length);
}

internal sealed record Sector(uint Address, uint Bytes, bool Writable);

internal sealed record DfuResult(int ErasedSectors, int Bytes, bool Started);

/// <summary>
/// STM32 system-memory USB loader client (DFU 1.1 with the ST extensions of AN3156), for chips
/// whose own USB port is the only connection.
/// </summary>
internal sealed partial class Dfu(IDfuDevice device, Action<int>? pause = null)
{
    public const byte Download = 1,
        Upload = 2,
        GetStatus = 3,
        ClearStatus = 4,
        Abort = 6;
    public const byte Idle = 2,
        DownloadSync = 3,
        DownloadBusy = 4,
        DownloadIdle = 5,
        ManifestSync = 6,
        UploadIdle = 9,
        Error = 10;
    public const int VendorId = 0x0483,
        ProductId = 0xDF11;

    /// <summary>Largest programming unit among the supported families (H7).</summary>
    public const int FlashWord = 32;

    /// <summary>Block numbers are 16 bits; the address pointer is set again long before that.</summary>
    private const int MaxBlocks = 30000;

    private readonly Action<int> pause = pause ?? Thread.Sleep;

    /// <summary>
    /// Sectors from the interface string, for example
    /// "@Internal Flash  /0x08000000/04*016Kg,01*064Kg,07*128Kg".
    /// </summary>
    public static List<Sector> ParseLayout(string text)
    {
        Match match = Layout().Match(text.Trim());
        if (!match.Success)
            throw new DeviceException("Unrecognized memory layout string from the device");
        uint address = uint.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var sectors = new List<Sector>();
        foreach (string part in match.Groups[2].Value.Split(','))
        {
            Match row = LayoutPart().Match(part);
            if (!row.Success)
                throw new DeviceException("Unrecognized memory layout string from the device");
            uint unit = row.Groups[3].Value switch
            {
                "K" => 1024u,
                "M" => 1024u * 1024u,
                _ => 1u,
            };
            uint size = uint.Parse(row.Groups[2].Value, CultureInfo.InvariantCulture) * unit;
            int flags = row.Groups[4].Value[0] - 'a' + 1; // bit 0 readable, bit 1 erasable, bit 2 writable
            for (int count = int.Parse(row.Groups[1].Value, CultureInfo.InvariantCulture); count > 0; count--)
            {
                sectors.Add(new Sector(address, size, (flags & 6) == 6));
                address += size;
            }
        }
        return sectors;
    }

    [GeneratedRegex(@"^@[^/]*/0x([0-9A-Fa-f]{8})/([^/]+)$")]
    private static partial Regex Layout();

    [GeneratedRegex(@"^\s*(\d+)\*(\d+)([ BKM])([a-g])\s*$")]
    private static partial Regex LayoutPart();

    public (byte Status, int PollMilliseconds, byte State) Status()
    {
        byte[] data = device.ControlIn(GetStatus, 0, 6);
        if (data.Length != 6)
            throw new DeviceException("Short status reply from the USB loader");
        return (data[0], data[1] | data[2] << 8 | data[3] << 16, data[4]);
    }

    /// <summary>Bring the loader to its idle state from whatever an earlier host left behind.</summary>
    public void ToIdle()
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            byte state = Status().State;
            if (state == Idle)
                return;
            device.ControlOut(state == Error ? ClearStatus : Abort, 0, default);
        }
        throw new DeviceException("The USB loader did not return to its idle state");
    }

    private void DownloadBlock(ushort block, ReadOnlySpan<byte> data, string what)
    {
        device.ControlOut(Download, block, data);
        // The first status starts the operation and says how long it takes.
        (byte status, int poll, byte state) = Status();
        if (state != DownloadBusy)
            throw new DeviceException($"{what} was not started by the device (state {state}, status {status})");
        pause(poll);
        (status, _, state) = Status();
        if (state != DownloadIdle || status != 0)
        {
            if (state == Error)
                device.ControlOut(ClearStatus, 0, default);
            throw new DeviceException($"{what} failed (state {state}, status {status})");
        }
    }

    private void Command(byte code, uint address, string what)
    {
        Span<byte> data = stackalloc byte[5];
        data[0] = code;
        BinaryPrimitives.WriteUInt32LittleEndian(data[1..], address);
        DownloadBlock(0, data, what);
    }

    public void SetAddress(uint address) => Command(0x21, address, $"Set address 0x{address:x8}");

    public void Erase(uint address) => Command(0x41, address, $"Erase at 0x{address:x8}");

    public void Write(uint address, ReadOnlySpan<byte> data)
    {
        SetAddress(address);
        int block = 0;
        for (int offset = 0; offset < data.Length; offset += device.Block, block++)
        {
            if (block >= MaxBlocks)
            {
                Write(address + (uint)offset, data[offset..]);
                return;
            }
            ReadOnlySpan<byte> part = data.Slice(offset, Math.Min(device.Block, data.Length - offset));
            DownloadBlock((ushort)(2 + block), part, $"Write at 0x{address + (uint)offset:x8}");
        }
    }

    public byte[] Read(uint address, int count)
    {
        byte[] result = new byte[count];
        int done = 0;
        while (done < count)
        {
            SetAddress(address + (uint)done);
            device.ControlOut(Abort, 0, default);
            for (int block = 0; done < count && block < MaxBlocks; block++)
            {
                int part = Math.Min(count - done, device.Block);
                byte[] data = device.ControlIn(Upload, (ushort)(2 + block), part);
                if (data.Length != part)
                    throw new DeviceException($"Short read at 0x{address + (uint)done:x8}");
                data.CopyTo(result, done);
                done += part;
            }
            device.ControlOut(Abort, 0, default);
        }
        return result;
    }

    /// <summary>Start the image at the address: a zero-length download, then one status request.</summary>
    public void Leave(uint address)
    {
        SetAddress(address);
        device.ControlOut(Download, 0, default);
        try
        {
            Status();
        }
        catch (Exception error) when (error is IOException or DeviceException) { } // The device may drop off the bus before it answers.
    }

    /// <summary>
    /// Erase the touched sectors, write, read back and optionally start. The loader reports no
    /// chip type; the only board check available here is that the image fits writable sectors of
    /// the layout the device declares and that this layout has the size the project expects.
    /// </summary>
    public static DfuResult Program(
        IDfuDevice device,
        string layoutText,
        byte[] image,
        uint flashBytes,
        bool run = true,
        Action<int>? pause = null
    )
    {
        List<Sector> sectors = ParseLayout(layoutText);
        uint start = sectors[0].Address;
        ulong total = sectors.Aggregate(0ul, (sum, sector) => sum + sector.Bytes);
        if (start != Elf.FlashBase || total != flashBytes)
            throw new DeviceException(
                $"The device declares {total} bytes of Flash at 0x{start:x8}, the project needs {flashBytes} at 0x{Elf.FlashBase:x8}; nothing was erased"
            );
        List<Segment> segments = Elf.Segments(image, Elf.FlashBase, flashBytes);
        List<Sector> touched = sectors
            .Where(sector =>
                segments.Any(segment =>
                    segment.Address < (ulong)sector.Address + sector.Bytes
                    && sector.Address < (ulong)segment.Address + (uint)segment.Data.Length
                )
            )
            .ToList();
        if (touched.Any(sector => !sector.Writable))
            throw new DeviceException(
                "The image touches a sector the device does not allow to be written; nothing was erased"
            );
        var dfu = new Dfu(device, pause);
        dfu.ToIdle();
        foreach (Sector sector in touched)
            dfu.Erase(sector.Address);
        // H7 Flash is programmed in 32-byte words and a word takes one write after an erase.
        // Segments that meet inside a word are merged first; this is harmless on parts that
        // program single bytes.
        foreach (Segment runPart in Elf.FlashRuns(segments, FlashWord))
            dfu.Write(runPart.Address, runPart.Data);
        foreach (Segment segment in segments)
            if (!dfu.Read(segment.Address, segment.Data.Length).AsSpan().SequenceEqual(segment.Data))
                throw new DeviceException(
                    $"Readback differs at 0x{segment.Address:x8}; the device does not hold the built image"
                );
        if (run)
            dfu.Leave(Elf.FlashBase);
        return new DfuResult(touched.Count, segments.Sum(segment => segment.Data.Length), run);
    }
}

/// <summary>A connected system loader: its DFU interface, declared Flash layout and transfer size.</summary>
internal sealed class UsbLoader : IDfuDevice, IDisposable
{
    private readonly WinUsbDevice usb;
    private readonly ushort dfuInterface;

    public string Layout { get; }
    public int Block { get; }

    private UsbLoader(WinUsbDevice usb, ushort dfuInterface, string layout, int block)
    {
        this.usb = usb;
        this.dfuInterface = dfuInterface;
        Layout = layout;
        Block = block;
    }

    /// <summary>Serial numbers of the STM32 system loaders on USB that this host can see.</summary>
    public static List<string> Connected() =>
        WinUsbDevice.Find(Dfu.VendorId, Dfu.ProductId).Select(WinUsbDevice.SerialOf).OfType<string>().ToList();

    /// <summary>Open the one connected loader, or the one with this serial number, and read what it declares.</summary>
    public static UsbLoader Open(string? serial = null)
    {
        List<string> found = WinUsbDevice
            .Find(Dfu.VendorId, Dfu.ProductId)
            .Where(path =>
                serial is null || string.Equals(WinUsbDevice.SerialOf(path), serial, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();
        if (found.Count == 0)
            throw new DeviceException(
                "No STM32 USB loader can be opened. On Windows the loader needs the WinUSB driver, installed once for the device \"STM32 BOOTLOADER\" (for example with Zadig)"
            );
        if (found.Count != 1)
            throw new DeviceException(
                $"Expected exactly one STM32 USB loader, found {found.Count}; select one by serial"
            );
        var usb = new WinUsbDevice(found[0]);
        try
        {
            List<(byte Kind, byte[] Bytes)> descriptors = usb.Descriptors();
            // The DFU functional descriptor declares the transfer size the loader accepts. A larger
            // block does not fail cleanly: an H743 loader answered with garbage afterwards.
            int block = descriptors
                .Where(row => row.Kind == 0x21 && row.Bytes.Length >= 7)
                .Select(row => row.Bytes[5] | row.Bytes[6] << 8)
                .FirstOrDefault();
            if (block is < 64 or > 4096)
                throw new DeviceException("The USB loader declares no usable transfer size");
            // The internal Flash is the alternate setting whose name starts with "@Internal Flash".
            foreach ((byte kind, byte[] row) in descriptors)
            {
                if (kind != 4 || row.Length < 9 || row[5] != 0xFE || row[6] != 1 || row[8] == 0)
                    continue;
                string name = usb.String(row[8]);
                if (!name.StartsWith("@Internal Flash", StringComparison.Ordinal))
                    continue;
                if (row[3] != 0)
                    usb.ControlOut(0x01, 11, row[3], row[2], default); // SET_INTERFACE
                return new UsbLoader(usb, row[2], name, block);
            }
            throw new DeviceException("The USB loader declares no internal Flash");
        }
        catch (Exception error)
        {
            usb.Dispose();
            if (error is IOException)
                throw new DeviceException(error.Message);
            throw;
        }
    }

    public void ControlOut(byte request, ushort value, ReadOnlySpan<byte> data) =>
        usb.ControlOut(0x21, request, value, dfuInterface, data);

    public byte[] ControlIn(byte request, ushort value, int length) =>
        usb.ControlIn(0xA1, request, value, dfuInterface, length);

    public void Dispose() => usb.Dispose();
}
