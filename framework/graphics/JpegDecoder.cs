// Licensed under the MIT license. See LICENSE in the repository root.
// A JPEG decoder in managed code for Bitmap: baseline and extended sequential DCT with Huffman coding,
// 8 bits a sample, one component (gray) or three (YCbCr), sampling factors 1 or 2, restart intervals.
// Progressive, arithmetic-coded, lossless and 12-bit files are refused. The image is decoded one
// MCU at a time straight into 16-bit pixels, so the working memory does not grow with the image.
using System;

namespace nanoFramework.UI
{
    internal sealed class JpegDecoder
    {
        private static readonly byte[] ZigZag =
        {
            0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
            35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63
        };

        // A Huffman table in the form of the standard: for every code length the smallest code, the largest code
        // and the index of its first value.
        private sealed class Table
        {
            public readonly int[] MinCode = new int[17], MaxCode = new int[18], First = new int[17];
            public readonly byte[] Values = new byte[256];
            public bool Present;
        }

        private readonly byte[] _d;
        private int _at;
        private readonly int[][] _quant = new int[4][];
        private readonly Table[] _dc = { new Table(), new Table(), new Table(), new Table() };
        private readonly Table[] _ac = { new Table(), new Table(), new Table(), new Table() };
        private int _width, _height, _components, _restart;
        private readonly int[] _h = new int[3], _v = new int[3], _q = new int[3], _dcTable = new int[3], _acTable = new int[3], _id = new int[3], _previous = new int[3];
        private int _bits, _bitCount;
        private bool _ended;
        private readonly int[] _block = new int[64];

        private JpegDecoder(byte[] data) { _d = data; }

        /// <summary>Decodes a JPEG file into 16-bit pixels with red in the high bits, row by row.</summary>
        public static ushort[] Decode(byte[] data, out int width, out int height)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            var decoder = new JpegDecoder(data);
            ushort[] pixels;
            try { pixels = decoder.Run(); }
            catch (IndexOutOfRangeException) { throw new ArgumentException("The JPEG file is cut short or damaged."); }
            width = decoder._width; height = decoder._height;
            return pixels;
        }

        private static Exception Bad(string what) => new ArgumentException("Not a JPEG file that can be decoded: " + what + ".");

        private int Word() { int value = (_d[_at] << 8) | _d[_at + 1]; _at += 2; return value; }

        private ushort[] Run()
        {
            if (_d.Length < 4 || _d[0] != 0xFF || _d[1] != 0xD8) throw Bad("no start of image");
            _at = 2;
            bool frame = false;
            while (true)
            {
                if (_d[_at] != 0xFF) throw Bad("a marker is missing");
                while (_d[_at] == 0xFF) _at++;
                int marker = _d[_at++];
                if (marker == 0xD9) throw Bad("no image data");
                if (marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7) || marker == 0x01) continue;
                int length = Word(), end = _at + length - 2;
                if (length < 2 || end > _d.Length) throw Bad("a segment is cut short");
                if (marker == 0xDB) Quantization(end);
                else if (marker == 0xC4) Huffman(end);
                else if (marker == 0xC0 || marker == 0xC1) { Frame(); frame = true; }
                else if (marker == 0xC2) throw new NotSupportedException("Progressive JPEG files are not decoded.");
                else if (marker >= 0xC3 && marker <= 0xCF && marker != 0xC8) throw new NotSupportedException("This kind of JPEG coding is not decoded.");
                else if (marker == 0xDD) _restart = Word();
                else if (marker == 0xDA)
                {
                    if (!frame) throw Bad("the scan comes before the frame");
                    Scan();
                    _at = end;
                    return Image();
                }
                _at = end;
            }
        }

        private void Quantization(int end)
        {
            while (_at < end)
            {
                int info = _d[_at++], index = info & 15;
                if (index > 3) throw Bad("a quantization table number");
                int[] table = _quant[index] = new int[64];
                for (int i = 0; i < 64; i++) table[ZigZag[i]] = (info >> 4) != 0 ? Word() : _d[_at++];
            }
        }

        private void Huffman(int end)
        {
            while (_at < end)
            {
                int info = _d[_at++], index = info & 15;
                if (index > 3 || (info >> 4) > 1) throw Bad("a Huffman table number");
                Table table = (info >> 4) == 0 ? _dc[index] : _ac[index];
                int counts = _at, total = 0, code = 0;
                _at += 16;
                for (int length = 1; length <= 16; length++)
                {
                    int count = _d[counts + length - 1];
                    table.First[length] = total; table.MinCode[length] = code;
                    code += count; total += count;
                    table.MaxCode[length] = count != 0 ? code - 1 : -1;
                    code <<= 1;
                }
                if (total > 256) throw Bad("a Huffman table");
                for (int i = 0; i < total; i++) table.Values[i] = _d[_at++];
                table.Present = true;
            }
        }

        private void Frame()
        {
            if (_d[_at++] != 8) throw new NotSupportedException("Only JPEG files of 8 bits a sample are decoded.");
            _height = Word(); _width = Word(); _components = _d[_at++];
            if (_width <= 0 || _height <= 0 || _width > 4096 || _height > 4096) throw Bad("the size");
            if (_components != 1 && _components != 3) throw new NotSupportedException("Only gray and YCbCr JPEG files are decoded.");
            for (int i = 0; i < _components; i++)
            {
                _id[i] = _d[_at++];
                _h[i] = _d[_at] >> 4; _v[i] = _d[_at++] & 15; _q[i] = _d[_at++];
                if (_h[i] < 1 || _h[i] > 2 || _v[i] < 1 || _v[i] > 2 || _q[i] > 3) throw new NotSupportedException("The sampling of this JPEG file is not decoded.");
            }
            // The first component carries the brightness and the finest sampling; the two colour components come one for a whole unit.
            if (_components == 3 && (_h[1] != 1 || _v[1] != 1 || _h[2] != 1 || _v[2] != 1)) throw new NotSupportedException("The sampling of this JPEG file is not decoded.");
            if (_components == 1) { _h[0] = 1; _v[0] = 1; }
        }

        private void Scan()
        {
            int count = _d[_at++];
            if (count != _components) throw new NotSupportedException("JPEG files with one scan a component are not decoded.");
            for (int i = 0; i < count; i++)
            {
                int id = _d[_at++], tables = _d[_at++], component = -1;
                for (int k = 0; k < _components; k++) if (_id[k] == id) component = k;
                if (component != i) throw Bad("the order of the components");
                _dcTable[i] = tables >> 4; _acTable[i] = tables & 15;
                if (_dcTable[i] > 3 || _acTable[i] > 3 || !_dc[_dcTable[i]].Present || !_ac[_acTable[i]].Present || _quant[_q[i]] == null) throw Bad("a table is missing");
            }
        }

        // ---- the entropy-coded data ----

        // A byte FF in the data is followed by 00; FF with anything else is a marker and ends the data.
        private int Bit()
        {
            if (_bitCount == 0)
            {
                if (_ended) return 0;
                int value = _d[_at++];
                if (value == 0xFF)
                {
                    int next = _d[_at];
                    if (next == 0) _at++;
                    else { _at--; _ended = true; return 0; }
                }
                _bits = value; _bitCount = 8;
            }
            _bitCount--;
            return (_bits >> _bitCount) & 1;
        }

        private int Bits(int count)
        {
            int value = 0;
            for (int i = 0; i < count; i++) value = (value << 1) | Bit();
            return value;
        }

        private int Symbol(Table table)
        {
            int code = 0;
            for (int length = 1; length <= 16; length++)
            {
                code = (code << 1) | Bit();
                if (code <= table.MaxCode[length] && table.MaxCode[length] >= 0) return table.Values[table.First[length] + code - table.MinCode[length]];
            }
            throw Bad("a code that no table holds");
        }

        // A number of 'size' bits whose first bit tells its sign.
        private int Value(int size)
        {
            if (size == 0) return 0;
            int value = Bits(size);
            return value < (1 << (size - 1)) ? value - (1 << size) + 1 : value;
        }

        // One block of 8 x 8: the coefficients are multiplied by the quantization table and transformed
        // into samples 0..255, written into 'target' at 'offset' with 'stride' samples a row.
        private void Block(int component, byte[] target, int offset, int stride)
        {
            int[] b = _block, quant = _quant[_q[component]];
            for (int i = 0; i < 64; i++) b[i] = 0;
            int difference = Value(Symbol(_dc[_dcTable[component]]));
            _previous[component] += difference;
            b[0] = _previous[component] * quant[0];
            Table ac = _ac[_acTable[component]];
            for (int k = 1; k < 64;)
            {
                int symbol = Symbol(ac), run = symbol >> 4, size = symbol & 15;
                if (size == 0)
                {
                    if (run != 15) break;
                    k += 16; continue;
                }
                k += run;
                if (k > 63) throw Bad("a block with too many coefficients");
                int position = ZigZag[k];
                b[position] = Value(size) * quant[position];
                k++;
            }
            // Columns, then rows. The constants are the cosines of the transform scaled by 4096.
            for (int i = 0; i < 8; i++)
            {
                if (b[i + 8] == 0 && b[i + 16] == 0 && b[i + 24] == 0 && b[i + 32] == 0 && b[i + 40] == 0 && b[i + 48] == 0 && b[i + 56] == 0)
                {
                    int flat = b[i] << 2;
                    b[i] = b[i + 8] = b[i + 16] = b[i + 24] = b[i + 32] = b[i + 40] = b[i + 48] = b[i + 56] = flat;
                    continue;
                }
                int p2 = b[i + 16], p3 = b[i + 48];
                int p1 = (p2 + p3) * 2217;
                int t2 = p1 + p3 * -7567, t3 = p1 + p2 * 3135;
                p2 = b[i]; p3 = b[i + 32];
                int t0 = (p2 + p3) << 12, t1 = (p2 - p3) << 12;
                int x0 = t0 + t3 + 512, x3 = t0 - t3 + 512, x1 = t1 + t2 + 512, x2 = t1 - t2 + 512;
                t0 = b[i + 56]; t1 = b[i + 40]; t2 = b[i + 24]; t3 = b[i + 8];
                p3 = t0 + t2; int p4 = t1 + t3; p1 = t0 + t3; p2 = t1 + t2;
                int p5 = (p3 + p4) * 4816;
                t0 *= 1223; t1 *= 8410; t2 *= 12586; t3 *= 6149;
                p1 = p5 + p1 * -3685; p2 = p5 + p2 * -10497; p3 *= -8034; p4 *= -1597;
                t3 += p1 + p4; t2 += p2 + p3; t1 += p2 + p4; t0 += p1 + p3;
                b[i] = (x0 + t3) >> 10; b[i + 56] = (x0 - t3) >> 10;
                b[i + 8] = (x1 + t2) >> 10; b[i + 48] = (x1 - t2) >> 10;
                b[i + 16] = (x2 + t1) >> 10; b[i + 40] = (x2 - t1) >> 10;
                b[i + 24] = (x3 + t0) >> 10; b[i + 32] = (x3 - t0) >> 10;
            }
            for (int row = 0; row < 8; row++)
            {
                int i = row * 8, to = offset + row * stride;
                int p2 = b[i + 2], p3 = b[i + 6];
                int p1 = (p2 + p3) * 2217;
                int t2 = p1 + p3 * -7567, t3 = p1 + p2 * 3135;
                p2 = b[i]; p3 = b[i + 4];
                int t0 = (p2 + p3) << 12, t1 = (p2 - p3) << 12;
                // Rounding, and 128 to bring the samples from -128..127 to 0..255.
                const int Bias = 65536 + (128 << 17);
                int x0 = t0 + t3 + Bias, x3 = t0 - t3 + Bias, x1 = t1 + t2 + Bias, x2 = t1 - t2 + Bias;
                t0 = b[i + 7]; t1 = b[i + 5]; t2 = b[i + 3]; t3 = b[i + 1];
                p3 = t0 + t2; int p4 = t1 + t3; p1 = t0 + t3; p2 = t1 + t2;
                int p5 = (p3 + p4) * 4816;
                t0 *= 1223; t1 *= 8410; t2 *= 12586; t3 *= 6149;
                p1 = p5 + p1 * -3685; p2 = p5 + p2 * -10497; p3 *= -8034; p4 *= -1597;
                t3 += p1 + p4; t2 += p2 + p3; t1 += p2 + p4; t0 += p1 + p3;
                target[to] = Clamp((x0 + t3) >> 17); target[to + 7] = Clamp((x0 - t3) >> 17);
                target[to + 1] = Clamp((x1 + t2) >> 17); target[to + 6] = Clamp((x1 - t2) >> 17);
                target[to + 2] = Clamp((x2 + t1) >> 17); target[to + 5] = Clamp((x2 - t1) >> 17);
                target[to + 3] = Clamp((x3 + t0) >> 17); target[to + 4] = Clamp((x3 - t0) >> 17);
            }
        }

        private static byte Clamp(int value) => value < 0 ? (byte)0 : value > 255 ? (byte)255 : (byte)value;

        private ushort[] Image()
        {
            int unitWidth = 8 * _h[0], unitHeight = 8 * _v[0];
            int across = (_width + unitWidth - 1) / unitWidth, down = (_height + unitHeight - 1) / unitHeight;
            ushort[] pixels = new ushort[_width * _height];
            byte[] luma = new byte[unitWidth * unitHeight], blue = new byte[64], red = new byte[64];
            int untilRestart = _restart;
            for (int unitY = 0; unitY < down; unitY++)
            {
                for (int unitX = 0; unitX < across; unitX++)
                {
                    if (_restart != 0 && untilRestart == 0)
                    {
                        // Drop the bits left in the byte, pass the restart marker, start the predictions again.
                        _bitCount = 0; _ended = false;
                        while (_d[_at] != 0xFF || _d[_at + 1] < 0xD0 || _d[_at + 1] > 0xD7) _at++;
                        _at += 2;
                        _previous[0] = _previous[1] = _previous[2] = 0;
                        untilRestart = _restart;
                    }
                    untilRestart--;
                    for (int v = 0; v < _v[0]; v++)
                        for (int h = 0; h < _h[0]; h++)
                            Block(0, luma, v * 8 * unitWidth + h * 8, unitWidth);
                    if (_components == 3) { Block(1, blue, 0, 8); Block(2, red, 0, 8); }
                    int left = unitX * unitWidth, top = unitY * unitHeight;
                    for (int y = 0; y < unitHeight && top + y < _height; y++)
                    {
                        int to = (top + y) * _width + left, chromaRow = (y / _v[0]) * 8;
                        for (int x = 0; x < unitWidth && left + x < _width; x++)
                        {
                            int light = luma[y * unitWidth + x], r, g, b;
                            if (_components == 1) r = g = b = light;
                            else
                            {
                                // Each pixel takes the colour sample of its place: the nearest one, not a blend of neighbours.
                                int chroma = chromaRow + x / _h[0], cb = blue[chroma] - 128, cr = red[chroma] - 128;
                                r = light + ((91881 * cr + 32768) >> 16);
                                g = light - ((22554 * cb + 46802 * cr + 32768) >> 16);
                                b = light + ((116130 * cb + 32768) >> 16);
                                if (r < 0) r = 0; else if (r > 255) r = 255;
                                if (g < 0) g = 0; else if (g > 255) g = 255;
                                if (b < 0) b = 0; else if (b > 255) b = 255;
                            }
                            pixels[to + x] = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));
                        }
                    }
                }
            }
            return pixels;
        }
    }
}
