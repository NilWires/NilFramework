using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NilFramework.Device;

/// <summary>Flash layout of a board that carries the NilFramework bootloader.</summary>
internal sealed record BooterLayout(int Chip, int PageBytes, uint Record, uint AppBase, uint FlashEnd);

internal sealed record BooterLoadResult(int ErasedPages, int Bytes, string Crc32, bool Started, string? PreviousApp);

/// <summary>
/// Host side of the NilFramework bootloader for STM32. It answers the same identity query as
/// the debug agent, on the same port with the same settings.
/// </summary>
internal sealed class Booter(IAgentLink link)
{
    /// <summary>Reserved at the start of Flash: code, then one record page.</summary>
    public const uint ReservedBytes = 16 * 1024;

    public static BooterLayout Layout(Profile profile)
    {
        int chip = profile.Platform == "STM32" && profile.Family == "G4" ? UartLoader.ProductOf(profile.Chip) : 0;
        if (chip != 0x479)
            throw new DeviceException("The NilFramework bootloader is not available for " + profile.Chip);
        int page = UartLoader.Chips[chip].PageBytes;
        return new BooterLayout(
            chip,
            page,
            Elf.FlashBase + ReservedBytes - (uint)page,
            Elf.FlashBase + ReservedBytes,
            Elf.FlashBase + profile.FlashBytes
        );
    }

    /// <summary>CRC-32/MPEG-2, the polynomial of the remote protocol's checksum packet.</summary>
    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xffffffff;
        foreach (byte value in data)
        {
            crc ^= (uint)value << 24;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04c11db7 : crc << 1;
        }
        return crc;
    }

    /// <summary>Frame with the remote protocol's binary escaping.</summary>
    public static byte[] Packet(ReadOnlySpan<byte> body)
    {
        var escaped = new List<byte>(body.Length + 8);
        foreach (byte value in body)
        {
            if (value is 0x23 or 0x24 or 0x7d or 0x2a)
            {
                escaped.Add(0x7d);
                escaped.Add((byte)(value ^ 0x20));
            }
            else
                escaped.Add(value);
        }
        int sum = 0;
        foreach (byte value in escaped)
            sum += value;
        return [(byte)'$', .. escaped, (byte)'#', .. Encoding.ASCII.GetBytes((sum & 255).ToString("x2"))];
    }

    public string Command(ReadOnlySpan<byte> body, double seconds = 5)
    {
        link.Write(Packet(body));
        long deadline = Environment.TickCount64 + (long)(seconds * 1000);
        var reply = new List<byte>();
        bool active = false;
        while (Environment.TickCount64 < deadline)
        {
            int value = link.ReadByte();
            if (value < 0)
                continue;
            if (value == '-' && !active)
                throw new DeviceException("The bootloader received a damaged packet");
            if (value == '$')
            {
                reply.Clear();
                active = true;
            }
            else if (active && value == '#')
            {
                int high = -1,
                    low = -1;
                while (Environment.TickCount64 < deadline + 500 && (high = link.ReadByte()) < 0) { }
                while (Environment.TickCount64 < deadline + 500 && (low = link.ReadByte()) < 0) { }
                if (
                    high < 0
                    || low < 0
                    || !int.TryParse([(char)high, (char)low], NumberStyles.HexNumber, null, out int checksum)
                    || checksum != (reply.Sum(b => b) & 255)
                )
                    throw new DeviceException("Corrupted reply from the bootloader");
                return Encoding.ASCII.GetString(reply.ToArray());
            }
            else if (active)
                reply.Add((byte)value);
        }
        throw new DeviceException("The bootloader did not answer");
    }

    public string Command(string body, double seconds = 5) => Command(Encoding.ASCII.GetBytes(body), seconds);

    private void Expect(ReadOnlySpan<byte> body, string what, double seconds = 5)
    {
        string reply = Command(body, seconds);
        if (reply != "OK")
            throw new DeviceException(
                what + " failed" + (reply.Length > 0 ? $" ({reply})" : ": the device does not understand the request")
            );
    }

    private void Expect(string body, string what, double seconds = 5) =>
        Expect(Encoding.ASCII.GetBytes(body), what, seconds);

    public JsonElement Info()
    {
        JsonElement found;
        try
        {
            found = JsonDocument.Parse(Convert.FromHexString(Command("qNilFrameworkInfo"))).RootElement.Clone();
        }
        catch (Exception error) when (error is FormatException or JsonException)
        {
            throw new DeviceException("The device did not answer with a bootloader identity");
        }
        if (
            found.ValueKind != JsonValueKind.Object
            || !found.TryGetProperty("mode", out JsonElement mode)
            || mode.GetString() != "booter"
        )
            throw new DeviceException("The device on this port is not in the NilFramework bootloader");
        return found;
    }

    /// <summary>Check the board, erase, write, let the bootloader verify and record, then start.</summary>
    public static BooterLoadResult Program(
        IAgentLink link,
        byte[] image,
        Profile profile,
        string buildId,
        bool run = true
    )
    {
        BooterLayout rows = Layout(profile);
        var client = new Booter(link);
        JsonElement found = client.Info();
        string revision = profile.Json.GetProperty("revision").GetString()!;
        foreach (
            (string key, string expected) in new[]
            {
                ("boardId", profile.Id),
                ("revision", revision),
                ("chip", rows.Chip.ToString(CultureInfo.InvariantCulture)),
                ("appBase", rows.AppBase.ToString(CultureInfo.InvariantCulture)),
                ("flashEnd", rows.FlashEnd.ToString(CultureInfo.InvariantCulture)),
                ("pageBytes", rows.PageBytes.ToString(CultureInfo.InvariantCulture)),
            }
        )
        {
            string? reported = found.TryGetProperty(key, out JsonElement value) ? value.ToString() : null;
            if (reported != expected)
                throw new DeviceException(
                    $"The bootloader reports {key} {reported}, the project needs {expected}; nothing was erased"
                );
        }
        string? protocol = found.TryGetProperty("protocol", out JsonElement version) ? version.ToString() : null;
        if (protocol != "1")
            throw new DeviceException($"Unsupported bootloader protocol {protocol}; nothing was erased");

        // Flash words to write and the contiguous bytes the record will describe.
        List<Segment> runs = Elf.FlashRuns(Elf.Segments(image, rows.AppBase, rows.FlashEnd - rows.AppBase), 8);
        if (runs[0].Address != rows.AppBase)
            throw new DeviceException("The firmware is not linked at the application base of this bootloader");
        byte[] whole = new byte[runs[^1].Address + (uint)runs[^1].Data.Length - rows.AppBase];
        Array.Fill(whole, (byte)0xff);
        foreach (Segment part in runs)
            part.Data.CopyTo(whole, (int)(part.Address - rows.AppBase));

        int page = rows.PageBytes,
            total = (whole.Length + page - 1) / page * page;
        for (int offset = 0; offset < total; offset += 16 * page)
            client.Expect(
                $"vFlashErase:{rows.AppBase + (uint)offset:x},{Math.Min(16 * page, total - offset):x}",
                "Erase",
                15
            );
        foreach (Segment part in runs)
        {
            for (int offset = 0; offset < part.Data.Length; offset += 512)
            {
                uint address = part.Address + (uint)offset;
                byte[] header = Encoding.ASCII.GetBytes($"vFlashWrite:{address:x}:");
                client.Expect(
                    [.. header, .. part.Data.AsSpan(offset, Math.Min(512, part.Data.Length - offset))],
                    $"Write at 0x{address:x8}"
                );
            }
        }
        uint crc = Crc32(whole);
        string reply = client.Command($"qCRC:{rows.AppBase:x},{whole.Length:x}", 15);
        if (reply != $"C{crc:x8}")
            throw new DeviceException(
                $"The device does not hold the built image (checksum {reply}); the old application was already removed and nothing will be started"
            );
        client.Expect($"vNfCommit:{whole.Length:x},{crc:x},{buildId}", "Recording the image", 15);
        if (run)
            client.Expect("vNfRun", "Starting the application");
        return new BooterLoadResult(
            total / page,
            whole.Length,
            crc.ToString("x8"),
            run,
            found.TryGetProperty("app", out JsonElement app) ? app.ToString() : null
        );
    }
}
