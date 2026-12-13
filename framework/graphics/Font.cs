// Licensed under the MIT license. See LICENSE in the repository root.
// The public surface follows nanoFramework.UI.Font of nanoFramework.Graphics, where the font is an
// object of the firmware. Here it reads the bytes of a .tinyfnt file in managed code. A font comes
// from the resources of the project: Resource.GetFont(Resource.FontResources.Name).
using System;

namespace nanoFramework.UI
{
    /// <summary>A bitmap font in the .tinyfnt format.</summary>
    public sealed class Font
    {
        /// <summary>The kerning value that leaves the character widths as they are.</summary>
        public const int DefaultKerning = 1024;

        private const uint Magic = 0xF995B0A8;
        private const int FontDescriptionSize = 24, BitmapDescriptionSize = 12, RangeSize = 12, CharacterSize = 4;

        private readonly byte[] _data;
        private readonly int _height, _offset, _ascent, _descent, _internalLeading, _externalLeading, _averageWidth, _maxWidth;
        private readonly int _rangeCount, _ranges, _characters, _characterCount, _bits, _bitmapHeight, _wordsInRow;
        private readonly bool _hasDefault;
        private readonly int _defaultOffset, _defaultInner, _defaultLeft, _defaultRight;

        // 'file' is a whole .tinyfnt file. The font keeps the array and does not copy it.
        internal Font(byte[] file)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            byte[] d = _data = file;
            if (d.Length < 28 || U32(0) != Magic) throw new ArgumentException("Not a .tinyfnt file.");
            // File header: magic, version, its own size, the size of a resource header, the number of resources.
            // Resource header: id, kind (2 is a font), padding, size.
            int header = (int)U32(8), resource = (int)U32(12);
            if (header < 20 || resource < 8 || header + resource + FontDescriptionSize + BitmapDescriptionSize > d.Length || d[header + 2] != 2)
                throw new ArgumentException("Not a .tinyfnt font resource.");
            int at = header + resource;
            _height = U16(at); _offset = S16(at + 2); _ascent = S16(at + 4); _descent = S16(at + 6);
            _internalLeading = S16(at + 8); _externalLeading = S16(at + 10); _averageWidth = S16(at + 12); _maxWidth = S16(at + 14);
            _rangeCount = U16(at + 16); _characterCount = U16(at + 18);
            at += FontDescriptionSize;
            int width = (int)U32(at); _bitmapHeight = (int)U32(at + 4);
            int flags = U16(at + 8), bitsPerPixel = d[at + 10];
            if (bitsPerPixel != 1 || (flags & 2) != 0 || width <= 0 || _bitmapHeight <= 0 || width > 65535 || _bitmapHeight > 255)
                throw new NotSupportedException("The font bitmap is not an uncompressed bitmap of 1 bit a pixel.");
            at += BitmapDescriptionSize;
            // One more range and one more character than counted close the tables: a width is the distance to the next offset.
            _ranges = at; at += (_rangeCount + 1) * RangeSize;
            _characters = at; at += (_characterCount + 1) * CharacterSize;
            _bits = at; _wordsInRow = (width + 31) / 32;
            if ((long)_bits + (long)_wordsInRow * _bitmapHeight * 4 > d.Length) throw new ArgumentException("The .tinyfnt file is cut short.");
            _hasDefault = Find((char)0xFFFD, out _defaultOffset, out _defaultInner, out _defaultLeft, out _defaultRight);
        }

        /// <summary>Gets the height of a line of text.</summary>
        public int Height => _height;

        /// <summary>Gets the average width of a character.</summary>
        public int AverageWidth => _averageWidth;

        /// <summary>Gets the width of the widest character.</summary>
        public int MaxWidth => _maxWidth;

        /// <summary>Gets the height above the base line.</summary>
        public int Ascent => _ascent;

        /// <summary>Gets the height below the base line.</summary>
        public int Descent => _descent;

        /// <summary>Gets the space inside the height that is above the characters.</summary>
        public int InternalLeading => _internalLeading;

        /// <summary>Gets the space to leave between lines.</summary>
        public int ExternalLeading => _externalLeading;

        /// <summary>Gets the width a character takes in a line, or 0 if the font cannot draw it.</summary>
        public int CharWidth(char c) => Glyph(c, out _, out int inner, out int left, out int right) ? left + inner + right : 0;

        /// <summary>Gets the size of a text drawn in one line.</summary>
        public void ComputeExtent(string text, out int width, out int height) => ComputeExtent(text, out width, out height, DefaultKerning);

        /// <summary>Gets the size of a text drawn in one line. Kerning other than the default is not applied.</summary>
        public void ComputeExtent(string text, out int width, out int height, int kerning)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            width = 0; height = _height;
            for (int i = 0; i < text.Length; i++) width += CharWidth(text[i]);
        }

        /// <summary>Gets the size a text takes when it is wrapped at words, whatever its length.</summary>
        public void ComputeTextInRect(string text, out int renderWidth, out int renderHeight) =>
            ComputeTextInRect(text, out renderWidth, out renderHeight, 0, 0, 65536, 0, (uint)(DrawTextOptions.IgnoreHeight | DrawTextOptions.WordWrap));

        /// <summary>Gets the size a text takes when it is wrapped at words in a width.</summary>
        public void ComputeTextInRect(string text, out int renderWidth, out int renderHeight, int availableWidth) =>
            ComputeTextInRect(text, out renderWidth, out renderHeight, 0, 0, availableWidth, 0, (uint)(DrawTextOptions.IgnoreHeight | DrawTextOptions.WordWrap));

        /// <summary>Gets the size a text takes in a rectangle with the options of Bitmap.DrawTextInRect.</summary>
        public void ComputeTextInRect(string text, out int renderWidth, out int renderHeight, int xRelStart, int yRelStart, int availableWidth, int availableHeight, uint dtFlags)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            Layout(null, 0, ref text, ref xRelStart, ref yRelStart, 0, 0, availableWidth, availableHeight, dtFlags, out renderWidth, out renderHeight);
        }

        // ---- used by Bitmap ----

        internal int LineHeight => _height + _externalLeading;

        // Draws one character with its left margin at x and the top of its line at y; returns the width it takes.
        internal int Draw(Bitmap bitmap, char c, int x, int y, ushort color)
        {
            if (!Glyph(c, out int offset, out int inner, out int left, out int right)) return 0;
            byte[] d = _data;
            for (int row = 0; row < _bitmapHeight; row++)
            {
                int line = _bits + row * _wordsInRow * 4;
                for (int column = 0; column < inner; column++)
                {
                    int bit = offset + column;
                    if ((d[line + (bit >> 3)] & (1 << (bit & 7))) != 0) bitmap.Plot(x + left + column, y + _offset + row, color);
                }
            }
            return left + inner + right;
        }

        internal int Draw(Bitmap bitmap, string text, int from, int count, int x, int y, ushort color)
        {
            for (int i = 0; i < count; i++) x += Draw(bitmap, text[from + i], x, y, color);
            return x;
        }

        // Draws (with a bitmap) or measures (without) a text in a rectangle, line by line. Returns whether all of it fitted.
        // On return 'text' is what did not fit, and the two starts tell where the next piece of text would go on.
        internal bool Layout(Bitmap bitmap, ushort color, ref string text, ref int xRelStart, ref int yRelStart, int x, int y, int width, int height, uint dtFlags, out int renderWidth, out int renderHeight)
        {
            bool wrap = (dtFlags & (uint)DrawTextOptions.WordWrap) != 0, ignoreHeight = (dtFlags & (uint)DrawTextOptions.IgnoreHeight) != 0;
            bool truncate = (dtFlags & (uint)DrawTextOptions.TruncateAtBottom) != 0;
            uint alignment = dtFlags & (uint)DrawTextOptions.AlignmentMask;
            int at = 0, lineHeight = LineHeight, startX = xRelStart, lineY = yRelStart, endX = xRelStart;
            renderWidth = 0; renderHeight = 0;
            while (at < text.Length)
            {
                if (!ignoreHeight && (truncate ? lineY >= height : lineY + _height > height))
                {
                    text = text.Substring(at); xRelStart = startX; yRelStart = lineY;
                    return false;
                }
                // One line: up to a line feed, or as many characters as fit, cut at the last space when wrapping at words.
                int count = 0, lineWidth = 0, breakCount = -1, breakWidth = 0, next = -1;
                while (at + count < text.Length)
                {
                    char c = text[at + count];
                    if (c == '\n') { next = at + count + 1; break; }
                    int charWidth = CharWidth(c);
                    if (startX + lineWidth + charWidth > width && count > 0)
                    {
                        if (wrap && c == ' ') next = at + count + 1;
                        else if (wrap && breakCount >= 0) { next = at + breakCount + 1; count = breakCount; lineWidth = breakWidth; }
                        else next = at + count;
                        break;
                    }
                    if (c == ' ') { breakCount = count; breakWidth = lineWidth; }
                    count++; lineWidth += charWidth;
                }
                if (next < 0) next = at + count;
                int lineX = alignment == (uint)DrawTextOptions.AlignmentCenter ? (width - lineWidth) / 2
                    : alignment == (uint)DrawTextOptions.AlignmentRight ? width - lineWidth : startX;
                if (bitmap != null) Draw(bitmap, text, at, count, x + lineX, y + lineY, color);
                endX = lineX + lineWidth;
                if (endX > renderWidth) renderWidth = endX;
                renderHeight = lineY + lineHeight;
                at = next;
                if (at < text.Length || (next > 0 && text[next - 1] == '\n')) { lineY += lineHeight; startX = 0; endX = 0; }
            }
            text = string.Empty; xRelStart = endX; yRelStart = lineY;
            return true;
        }

        // ---- the file ----

        private bool Glyph(char c, out int offset, out int inner, out int left, out int right)
        {
            if (Find(c, out offset, out inner, out left, out right)) return true;
            offset = _defaultOffset; inner = _defaultInner; left = _defaultLeft; right = _defaultRight;
            return _hasDefault;
        }

        // A range: index of its first character (4 bytes), first and last character code (2 and 2), offset of the range
        // in the bitmap (4). A character: offset in its range (2), left and right margin (1 and 1, signed).
        private bool Find(char c, out int offset, out int inner, out int left, out int right)
        {
            for (int i = 0; i < _rangeCount; i++)
            {
                int range = _ranges + i * RangeSize;
                if (c < U16(range + 4) || c > U16(range + 6)) continue;
                int index = (int)U32(range) + c - U16(range + 4);
                if (index < 0 || index >= _characterCount) break;
                int character = _characters + index * CharacterSize;
                offset = (int)U32(range + 8) + U16(character);
                left = (sbyte)_data[character + 2]; right = (sbyte)_data[character + 3];
                inner = c == U16(range + 6)
                    ? (int)U32(range + RangeSize + 8) + U16(character + CharacterSize) - offset
                    : U16(character + CharacterSize) - U16(character);
                if (inner < 0 || offset < 0 || offset + inner > _wordsInRow * 32) break;
                return true;
            }
            offset = 0; inner = 0; left = 0; right = 0;
            return false;
        }

        private int U16(int at) => _data[at] | (_data[at + 1] << 8);
        private int S16(int at) => (short)(_data[at] | (_data[at + 1] << 8));
        private uint U32(int at) => (uint)(_data[at] | (_data[at + 1] << 8) | (_data[at + 2] << 16)) | ((uint)_data[at + 3] << 24);
    }
}
