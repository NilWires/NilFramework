using System.Buffers.Binary;

namespace NilFramework.Device;

/// <summary>One loadable part of a firmware image: where it goes in Flash and its bytes.</summary>
internal sealed record Segment(uint Address, byte[] Data);

internal static class Elf
{
    public const uint FlashBase = 0x08000000;

    /// <summary>Loadable little-endian ELF32 segments by physical (load) address, in address order.</summary>
    public static List<Segment> Segments(byte[] image, uint flashBase, uint flashBytes)
    {
        if (
            image.Length < 52
            || image[0] != 0x7f
            || image[1] != 'E'
            || image[2] != 'L'
            || image[3] != 'F'
            || image[4] != 1
            || image[5] != 1
        )
            throw new DeviceException("A little-endian ELF32 firmware image is required");
        uint headers = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(28));
        int entrySize = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(42));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(44));
        var segments = new List<Segment>();
        for (int index = 0; index < count; index++)
        {
            long at = headers + (long)index * entrySize;
            if (entrySize < 32 || at + 32 > image.Length)
                throw new DeviceException("The firmware image has a damaged program header table");
            ReadOnlySpan<byte> header = image.AsSpan((int)at, 32);
            uint kind = BinaryPrimitives.ReadUInt32LittleEndian(header);
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            uint physical = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
            uint fileSize = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
            if (kind != 1 || fileSize == 0)
                continue;
            if ((ulong)offset + fileSize > (ulong)image.Length)
                throw new DeviceException("The firmware image is truncated");
            if (physical < flashBase || (ulong)physical + fileSize > (ulong)flashBase + flashBytes)
                throw new DeviceException(
                    $"The image has data at 0x{physical:x8}, outside the device Flash; nothing was erased"
                );
            segments.Add(new Segment(physical, image.AsSpan((int)offset, (int)fileSize).ToArray()));
        }
        if (segments.Count == 0)
            throw new DeviceException("The firmware image has nothing to load");
        segments.Sort((a, b) => a.Address.CompareTo(b.Address));
        for (int index = 1; index < segments.Count; index++)
            if (segments[index - 1].Address + (ulong)segments[index - 1].Data.Length > segments[index].Address)
                throw new DeviceException("The firmware image has overlapping segments");
        return segments;
    }

    /// <summary>
    /// Merge segments into runs of whole Flash words. Several chip families program one
    /// protected word at a time (G4: 8 bytes, H7: 32 bytes), and a word takes one write after an
    /// erase. Two segments often meet inside one word, so every word is assembled from all
    /// segments first; bytes no segment covers stay 0xff, and words without data are not written.
    /// </summary>
    public static List<Segment> FlashRuns(IEnumerable<Segment> segments, int word)
    {
        var words = new SortedDictionary<uint, byte[]>();
        foreach (Segment segment in segments)
        {
            for (int offset = 0; offset < segment.Data.Length; offset++)
            {
                uint position = segment.Address + (uint)offset;
                uint start = position - position % (uint)word;
                if (!words.TryGetValue(start, out byte[]? bytes))
                {
                    bytes = new byte[word];
                    Array.Fill(bytes, (byte)0xff);
                    words[start] = bytes;
                }
                bytes[position - start] = segment.Data[offset];
            }
        }
        var runs = new List<(uint Address, List<byte> Data)>();
        foreach ((uint start, byte[] bytes) in words)
        {
            if (runs.Count > 0 && runs[^1].Address + (uint)runs[^1].Data.Count == start)
                runs[^1].Data.AddRange(bytes);
            else
                runs.Add((start, new List<byte>(bytes)));
        }
        return runs.Select(run => new Segment(run.Address, run.Data.ToArray())).ToList();
    }
}
