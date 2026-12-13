// Licensed under the MIT license. See LICENSE in the repository root.
// A GIF decoder in managed code for Bitmap: the first image of a GIF87a or GIF89a file, with a global or
// local colour table, interlaced or not. Later images of an animation are not read.
using System;

namespace nanoFramework.UI
{
    internal static class GifDecoder
    {
        /// <summary>Decodes the first image of a GIF file into 16-bit pixels with red in the high bits, row by row,
        /// on a canvas of the size the file states. Pixels the image leaves out or marks transparent are black;
        /// 'transparent' tells whether there were any.</summary>
        public static ushort[] Decode(byte[] data, out int width, out int height, out bool transparent)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            try { return Run(data, out width, out height, out transparent); }
            catch (IndexOutOfRangeException) { throw new ArgumentException("The GIF file is cut short or damaged."); }
        }

        private static ushort[] Run(byte[] d, out int width, out int height, out bool transparent)
        {
            if (d.Length < 13 || d[0] != 'G' || d[1] != 'I' || d[2] != 'F' || d[3] != '8' || (d[4] != '7' && d[4] != '9') || d[5] != 'a')
                throw new ArgumentException("Not a GIF file.");
            width = d[6] | (d[7] << 8); height = d[8] | (d[9] << 8);
            if (width <= 0 || height <= 0 || width > 4096 || height > 4096) throw new ArgumentException("Not a GIF file of a size that can be decoded.");
            int at = 13, globalTable = -1, globalColors = 0, transparentIndex = -1;
            if ((d[10] & 0x80) != 0) { globalTable = at; globalColors = 2 << (d[10] & 7); at += 3 * globalColors; }
            transparent = false;
            while (true)
            {
                int kind = d[at++];
                if (kind == 0x3B) throw new ArgumentException("The GIF file holds no image.");
                if (kind == 0x21)
                {
                    int label = d[at++];
                    // The graphic control extension names the transparent colour of the image that follows.
                    if (label == 0xF9 && d[at] == 4 && (d[at + 1] & 1) != 0) transparentIndex = d[at + 4];
                    while (d[at] != 0) at += d[at] + 1;
                    at++;
                    continue;
                }
                if (kind != 0x2C) throw new ArgumentException("The GIF file is damaged.");
                int left = d[at] | (d[at + 1] << 8), top = d[at + 2] | (d[at + 3] << 8);
                int imageWidth = d[at + 4] | (d[at + 5] << 8), imageHeight = d[at + 6] | (d[at + 7] << 8), flags = d[at + 8];
                at += 9;
                int table = globalTable, colors = globalColors;
                if ((flags & 0x80) != 0) { table = at; colors = 2 << (flags & 7); at += 3 * colors; }
                if (table < 0) throw new ArgumentException("The GIF file has no colour table.");
                ushort[] palette = new ushort[256];
                for (int i = 0; i < colors; i++)
                {
                    int red = d[table + 3 * i], green = d[table + 3 * i + 1], blue = d[table + 3 * i + 2];
                    palette[i] = (ushort)(((red & 0xF8) << 8) | ((green & 0xFC) << 3) | (blue >> 3));
                }
                ushort[] pixels = new ushort[width * height];
                if (left != 0 || top != 0 || imageWidth != width || imageHeight != height) transparent = true;
                Image(d, at, pixels, width, height, left, top, imageWidth, imageHeight, (flags & 0x40) != 0, palette, transparentIndex, ref transparent);
                return pixels;
            }
        }

        // The image data: a code size, then blocks of up to 255 bytes that together hold codes of growing length,
        // lowest bit first. A code is a colour, "clear the table", "end", or a sequence of colours seen before.
        private static void Image(byte[] d, int at, ushort[] pixels, int width, int height, int left, int top, int imageWidth, int imageHeight,
            bool interlaced, ushort[] palette, int transparentIndex, ref bool transparent)
        {
            int minimum = d[at++];
            if (minimum < 2 || minimum > 8) throw new ArgumentException("The GIF file is damaged.");
            int clear = 1 << minimum, end = clear + 1, next = clear + 2, size = minimum + 1, previous = -1, first = 0;
            ushort[] prefix = new ushort[4096];
            byte[] suffix = new byte[4096], stack = new byte[4097];
            for (int i = 0; i < clear; i++) suffix[i] = (byte)i;
            int bits = 0, bitCount = 0, blockLeft = 0, x = 0, row = 0, pass = 0, count = imageWidth * imageHeight, done = 0;
            while (done < count)
            {
                while (bitCount < size)
                {
                    if (blockLeft == 0)
                    {
                        blockLeft = d[at++];
                        if (blockLeft == 0) return;
                    }
                    bits |= d[at++] << bitCount; bitCount += 8; blockLeft--;
                }
                int code = bits & ((1 << size) - 1);
                bits >>= size; bitCount -= size;
                if (code == clear) { next = clear + 2; size = minimum + 1; previous = -1; continue; }
                if (code == end) return;
                int depth = 0, current = code;
                if (previous < 0)
                {
                    if (code >= clear) throw new ArgumentException("The GIF file is damaged.");
                    first = code;
                }
                else
                {
                    // A code one past the table is the previous sequence followed by its own first colour.
                    if (code > next || code >= 4096) throw new ArgumentException("The GIF file is damaged.");
                    if (code == next) { stack[depth++] = (byte)first; current = previous; }
                }
                while (current >= clear)
                {
                    if (current >= 4096 || depth >= 4096) throw new ArgumentException("The GIF file is damaged.");
                    stack[depth++] = suffix[current]; current = prefix[current];
                }
                first = current;
                stack[depth++] = (byte)current;
                if (previous >= 0 && next < 4096)
                {
                    prefix[next] = (ushort)previous; suffix[next] = (byte)first; next++;
                    if (next == (1 << size) && size < 12) size++;
                }
                previous = code;
                while (depth > 0 && done < count)
                {
                    int index = stack[--depth], px = left + x, py = top + row;
                    if (index == transparentIndex) transparent = true;
                    else if (px < width && py < height) pixels[py * width + px] = palette[index];
                    done++;
                    if (++x == imageWidth)
                    {
                        x = 0;
                        if (!interlaced) row++;
                        else
                        {
                            // Every eighth row from 0, then from 4, every fourth from 2, every second from 1.
                            row += pass == 0 || pass == 1 ? 8 : pass == 2 ? 4 : 2;
                            while (row >= imageHeight && pass < 3) { pass++; row = pass == 1 ? 4 : pass == 2 ? 2 : 1; }
                        }
                    }
                }
            }
        }
    }
}
