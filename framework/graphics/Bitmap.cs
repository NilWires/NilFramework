// Licensed under the MIT license. See LICENSE in the repository root.
// The public surface follows nanoFramework.UI.Bitmap of nanoFramework.Graphics, where every drawing
// call is C++ code of the firmware. Here the bitmap is an array of 16-bit pixels and the drawing is
// managed code. Images come from .bmp, JPEG and GIF bytes (BmpDecoder below, JpegDecoder.cs, GifDecoder.cs).
using System;
using System.Drawing;

namespace nanoFramework.UI
{
    /// <summary>An image in memory, 16 bits a pixel, that is drawn on and then sent to the display.</summary>
    public sealed class Bitmap : IDisposable
    {
        /// <summary>The value of opacity that replaces what is underneath.</summary>
        public const ushort OpacityOpaque = 256;

        /// <summary>The value of opacity that draws nothing.</summary>
        public const ushort OpacityTransparent = 0;

        /// <summary>Gets the width of the display, or 0 before the display is initialized.</summary>
        public static int MaxWidth => DisplayControl.IsReady ? DisplayControl.ScreenWidth : 0;

        /// <summary>Gets the height of the display, or 0 before the display is initialized.</summary>
        public static int MaxHeight => DisplayControl.IsReady ? DisplayControl.ScreenHeight : 0;

        /// <summary>Gets the horizontal center of the display.</summary>
        public static int CenterX => (MaxWidth - 1) / 2;

        /// <summary>Gets the vertical center of the display.</summary>
        public static int CenterY => (MaxHeight - 1) / 2;

        private ushort[] _pixels;
        private readonly int _width, _height;
        private int _clipLeft, _clipTop, _clipRight, _clipBottom;   // right and bottom are one past the last pixel
        private bool _keyed;
        private ushort _key;

        /// <summary>Creates a black bitmap. It takes two bytes a pixel from the managed heap.</summary>
        public Bitmap(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentException("A bitmap needs a positive width and height.");
            _width = width; _height = height; _pixels = new ushort[width * height];
            _clipRight = width; _clipBottom = height;
        }

        /// <summary>Creates a black bitmap.</summary>
        public Bitmap(Size size) : this(size.Width, size.Height) { }

        /// <summary>Gets the width in pixels.</summary>
        public int Width => _width;

        /// <summary>Gets the height in pixels.</summary>
        public int Height => _height;

        /// <summary>Releases the pixels.</summary>
        public void Dispose() { _pixels = null; }

        private ushort[] Pixels => _pixels ?? throw new ObjectDisposedException();

        // ---- to the display ----

        /// <summary>Sends the bitmap to the display, its top left pixel to the top left of the screen.</summary>
        public void Flush() => Flush(0, 0, _width, _height, 0, 0);

        /// <summary>Sends a part of the bitmap to the same place of the display.</summary>
        public void Flush(int x, int y, int width, int height) => Flush(x, y, width, height, x, y);

        /// <summary>Sends a part of the bitmap to the same place of the display.</summary>
        public void Flush(Rectangle rectangle) => Flush(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);

        /// <summary>Sends a part of the bitmap to a place of the display. What falls outside either is left out.</summary>
        public void Flush(int srcX, int srcY, int width, int height, int screenX, int screenY)
        {
            ushort[] pixels = Pixels;
            if (srcX < 0) { width += srcX; screenX -= srcX; srcX = 0; }
            if (srcY < 0) { height += srcY; screenY -= srcY; srcY = 0; }
            if (screenX < 0) { width += screenX; srcX -= screenX; screenX = 0; }
            if (screenY < 0) { height += screenY; srcY -= screenY; screenY = 0; }
            if (width > _width - srcX) width = _width - srcX;
            if (height > _height - srcY) height = _height - srcY;
            if (width > DisplayControl.ScreenWidth - screenX) width = DisplayControl.ScreenWidth - screenX;
            if (height > DisplayControl.ScreenHeight - screenY) height = DisplayControl.ScreenHeight - screenY;
            if (width <= 0 || height <= 0) return;
            DisplayControl.WriteRegion(screenX, screenY, width, height, pixels, srcY * _width + srcX, _width);
        }

        /// <summary>Sends a part of the bitmap to a place of the display.</summary>
        public void Flush(Rectangle source, Point destination) =>
            Flush(source.X, source.Y, source.Width, source.Height, destination.X, destination.Y);

        // ---- pixels ----

        /// <summary>Makes every pixel black, whatever the clipping rectangle.</summary>
        public void Clear() { ushort[] pixels = Pixels; for (int i = 0; i < pixels.Length; i++) pixels[i] = 0; }

        /// <summary>Limits all later drawing to a rectangle of the bitmap.</summary>
        public void SetClippingRectangle(int x, int y, int width, int height)
        {
            int right = x + width, bottom = y + height;
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (right > _width) right = _width;
            if (bottom > _height) bottom = _height;
            if (right < x) right = x;
            if (bottom < y) bottom = y;
            _clipLeft = x; _clipTop = y; _clipRight = right; _clipBottom = bottom;
        }

        /// <summary>Limits all later drawing to a rectangle of the bitmap.</summary>
        public void SetClippingRectangle(Rectangle rectangle) =>
            SetClippingRectangle(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);

        /// <summary>Sets one pixel.</summary>
        public void SetPixel(int xPos, int yPos, Color color) => Plot(Pixels, xPos, yPos, DisplayControl.Pixel(color), OpacityOpaque);

        /// <summary>Sets one pixel.</summary>
        public void SetPixel(Point point, Color color) => SetPixel(point.X, point.Y, color);

        /// <summary>Gets one pixel as the display shows it: 5, 6 and 5 bits of red, green and blue. Black outside the bitmap.</summary>
        public Color GetPixel(int xPos, int yPos)
        {
            ushort[] pixels = Pixels;
            if (xPos < 0 || yPos < 0 || xPos >= _width || yPos >= _height) return Color.Black;
            return FromPixel(pixels[yPos * _width + xPos]);
        }

        /// <summary>Gets one pixel.</summary>
        public Color GetPixel(Point point) => GetPixel(point.X, point.Y);

        /// <summary>Pixels of this color are skipped when the bitmap is drawn on another one.</summary>
        public void MakeTransparent(Color color) { _keyed = true; _key = DisplayControl.Pixel(color); }

        // ---- lines ----

        /// <summary>Draws a line. A thickness above 1 draws a square of that size at every point of the line.</summary>
        public void DrawLine(Color color, int thickness, int x0, int y0, int x1, int y1)
        {
            ushort[] pixels = Pixels; ushort value = DisplayControl.Pixel(color);
            if (thickness < 1) thickness = 1;
            int before = (thickness - 1) / 2;
            int dx = x1 > x0 ? x1 - x0 : x0 - x1, dy = y1 > y0 ? y1 - y0 : y0 - y1;
            int stepX = x0 < x1 ? 1 : -1, stepY = y0 < y1 ? 1 : -1, error = dx - dy;
            while (true)
            {
                if (thickness == 1) Plot(pixels, x0, y0, value, OpacityOpaque);
                else for (int row = 0; row < thickness; row++) Span(pixels, x0 - before, x0 - before + thickness - 1, y0 - before + row, value, OpacityOpaque);
                if (x0 == x1 && y0 == y1) break;
                int twice = 2 * error;
                if (twice > -dy) { error -= dy; x0 += stepX; }
                if (twice < dx) { error += dx; y0 += stepY; }
            }
        }

        /// <summary>Draws a line.</summary>
        public void DrawLine(Color color, int thickness, Point start, Point end) =>
            DrawLine(color, thickness, start.X, start.Y, end.X, end.Y);

        // ---- rectangles ----

        /// <summary>Draws the outline of a rectangle. As in nanoFramework, half of a thick outline lies outside the rectangle.</summary>
        public void DrawRectangle(int x, int y, int width, int height, int thickness, Color color)
        {
            Brush none = default;
            int outset = thickness / 2;
            if (width > 0 && height > 0) Shape(x - outset, y - outset, width + 2 * outset, height + 2 * outset, 0, 0, DisplayControl.Pixel(color), thickness, ref none);
        }

        /// <summary>Draws the outline of a rectangle.</summary>
        public void DrawRectangle(Rectangle rectangle, int thickness, Color color) =>
            DrawRectangle(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, thickness, color);

        /// <summary>Draws a rectangle, with round corners if the radii are positive: an outline, and a fill that
        /// goes from one color at one point to another color at another point. An opacity of 0 leaves the inside alone.</summary>
        public void DrawRectangle(
            Color colorOutline, int thicknessOutline,
            int x, int y, int width, int height, int xCornerRadius, int yCornerRadius,
            Color colorGradientStart, int xGradientStart, int yGradientStart,
            Color colorGradientEnd, int xGradientEnd, int yGradientEnd,
            ushort opacity = OpacityOpaque)
        {
            if (width <= 0 || height <= 0 || xCornerRadius < 0 || yCornerRadius < 0) return;
            Brush brush = new Brush(colorGradientStart, xGradientStart, yGradientStart, colorGradientEnd, xGradientEnd, yGradientEnd, opacity);
            if (xCornerRadius > 0 && yCornerRadius > 0)
            {
                // nanoFramework draws nothing when the corners would overlap.
                if (2 * xCornerRadius > width - 1 || 2 * yCornerRadius > height - 1) return;
                Shape(x, y, width, height, xCornerRadius, yCornerRadius, DisplayControl.Pixel(colorOutline), thicknessOutline, ref brush);
            }
            else
            {
                int outset = thicknessOutline / 2;
                Shape(x - outset, y - outset, width + 2 * outset, height + 2 * outset, 0, 0, DisplayControl.Pixel(colorOutline), thicknessOutline, ref brush);
            }
        }

        /// <summary>Draws a rectangle with an outline and a fill.</summary>
        public void DrawRectangle(
            Color colorOutline, int thicknessOutline,
            Rectangle rectangle, int xCornerRadius, int yCornerRadius,
            Color colorGradientStart, Point gradientStartPoint,
            Color colorGradientEnd, Point gradientEndPoint,
            ushort opacity = OpacityOpaque) =>
            DrawRectangle(colorOutline, thicknessOutline, rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height,
                xCornerRadius, yCornerRadius, colorGradientStart, gradientStartPoint.X, gradientStartPoint.Y,
                colorGradientEnd, gradientEndPoint.X, gradientEndPoint.Y, opacity);

        /// <summary>Draws the outline of a rectangle with round corners.</summary>
        public void DrawRoundRectangle(int x, int y, int width, int height, int thickness, int xCornerRadius, int yCornerRadius, Color color) =>
            DrawRectangle(color, thickness, x, y, width, height, xCornerRadius, yCornerRadius, Color.Black, 0, 0, Color.Black, 0, 0, OpacityTransparent);

        /// <summary>Draws the outline of a rectangle with round corners.</summary>
        public void DrawRoundRectangle(Rectangle rectangle, int thickness, int xCornerRadius, int yCornerRadius, Color color) =>
            DrawRoundRectangle(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, thickness, xCornerRadius, yCornerRadius, color);

        /// <summary>Draws the outline of a rectangle with round corners.</summary>
        public void DrawRoundRectangle(Rectangle rectangle, int thickness, int cornerRadius, Color color) =>
            DrawRoundRectangle(rectangle, thickness, cornerRadius, cornerRadius, color);

        /// <summary>Fills a rectangle with one color.</summary>
        public void FillRectangle(int x, int y, int width, int height, Color color, ushort opacity = OpacityOpaque) =>
            DrawRectangle(color, 0, x, y, width, height, 0, 0, color, 0, 0, color, 0, 0, opacity);

        /// <summary>Fills a rectangle with one color.</summary>
        public void FillRectangle(Rectangle rectangle, Color color, ushort opacity = OpacityOpaque) =>
            FillRectangle(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, color, opacity);

        /// <summary>Fills a rectangle with round corners.</summary>
        public void FillRoundRectangle(int x, int y, int width, int height, int xCornerRadius, int yCornerRadius, Color color, ushort opacity = OpacityOpaque) =>
            DrawRectangle(color, 0, x, y, width, height, xCornerRadius, yCornerRadius, color, 0, 0, color, 0, 0, opacity);

        /// <summary>Fills a rectangle with round corners.</summary>
        public void FillRoundRectangle(Rectangle rectangle, int xCornerRadius, int yCornerRadius, Color color, ushort opacity = OpacityOpaque) =>
            FillRoundRectangle(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, xCornerRadius, yCornerRadius, color, opacity);

        /// <summary>Fills a rectangle with round corners.</summary>
        public void FillRoundRectangle(Rectangle rectangle, int cornerRadius, Color color, ushort opacity = OpacityOpaque) =>
            FillRoundRectangle(rectangle, cornerRadius, cornerRadius, color, opacity);

        /// <summary>Fills a rectangle with a color that changes along the line between two points of the bitmap.</summary>
        public void FillGradientRectangle(int x, int y, int width, int height,
            Color colorGradientStart, int xGradientStart, int yGradientStart,
            Color colorGradientEnd, int xGradientEnd, int yGradientEnd, ushort opacity = OpacityOpaque) =>
            DrawRectangle(Color.Black, 0, x, y, width, height, 0, 0, colorGradientStart, xGradientStart, yGradientStart,
                colorGradientEnd, xGradientEnd, yGradientEnd, opacity);

        /// <summary>Fills a rectangle with a gradient.</summary>
        public void FillGradientRectangle(Rectangle rectangle,
            Color colorGradientStart, Point gradientStartPoint,
            Color colorGradientEnd, Point gradientEndPoint, ushort opacity = OpacityOpaque) =>
            FillGradientRectangle(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, colorGradientStart,
                gradientStartPoint.X, gradientStartPoint.Y, colorGradientEnd, gradientEndPoint.X, gradientEndPoint.Y, opacity);

        // ---- ellipses ----

        /// <summary>Draws an ellipse around a center: an outline, and a fill unless the opacity is 0.</summary>
        public void DrawEllipse(
            Color colorOutline, int thicknessOutline,
            int x, int y, int xRadius, int yRadius,
            Color colorGradientStart, int xGradientStart, int yGradientStart,
            Color colorGradientEnd, int xGradientEnd, int yGradientEnd,
            ushort opacity = OpacityOpaque)
        {
            if (xRadius < 0 || yRadius < 0) return;
            Brush brush = new Brush(colorGradientStart, xGradientStart, yGradientStart, colorGradientEnd, xGradientEnd, yGradientEnd, opacity);
            Shape(x - xRadius, y - yRadius, 2 * xRadius + 1, 2 * yRadius + 1, xRadius, yRadius, DisplayControl.Pixel(colorOutline), thicknessOutline, ref brush);
        }

        /// <summary>Draws an ellipse.</summary>
        public void DrawEllipse(
            Color colorOutline, int thicknessOutline,
            Point point, int xRadius, int yRadius,
            Color colorGradientStart, Point gradientStartPoint,
            Color colorGradientEnd, Point gradientEndPoint,
            ushort opacity = OpacityOpaque) => DrawEllipse(colorOutline, thicknessOutline, point.X, point.Y, xRadius, yRadius,
            colorGradientStart, gradientStartPoint.X, gradientStartPoint.Y, colorGradientEnd, gradientEndPoint.X,
            gradientEndPoint.Y, opacity);

        /// <summary>Draws an ellipse with an outline one pixel thick. As in nanoFramework, the inside becomes black.</summary>
        public void DrawEllipse(Color colorOutline, int x, int y, int xRadius, int yRadius) =>
            DrawEllipse(colorOutline, 1, x, y, xRadius, yRadius, Color.Black, 0, 0, Color.Black, 0, 0, OpacityOpaque);

        /// <summary>Draws an ellipse with an outline one pixel thick.</summary>
        public void DrawEllipse(Color colorOutline, Point point, int xRadius, int yRadius) =>
            DrawEllipse(colorOutline, point.X, point.Y, xRadius, yRadius);

        // ---- images ----

        /// <summary>Draws a part of another bitmap. Pixels of its transparent color are skipped.</summary>
        public void DrawImage(int xDst, int yDst, Bitmap bitmap, int xSrc, int ySrc, int width, int height, ushort opacity = OpacityOpaque) =>
            StretchImage(xDst, yDst, width, height, bitmap, xSrc, ySrc, width, height, opacity);

        /// <summary>Draws a part of another bitmap.</summary>
        public void DrawImage(Point point, Bitmap bitmap, Rectangle rectangle, ushort opacity = OpacityOpaque) =>
            DrawImage(point.X, point.Y, bitmap, rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, opacity);

        /// <summary>Draws another bitmap.</summary>
        public void DrawImage(Point point, Bitmap bitmap, ushort opacity = OpacityOpaque)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            DrawImage(point.X, point.Y, bitmap, 0, 0, bitmap._width, bitmap._height, opacity);
        }

        /// <summary>Draws another bitmap stretched to a size; every pixel takes the nearest pixel of the source.</summary>
        public void StretchImage(int xDst, int yDst, Bitmap sourceBitmap, int width, int height, ushort opacity = OpacityOpaque)
        {
            if (sourceBitmap == null) throw new ArgumentNullException(nameof(sourceBitmap));
            StretchImage(xDst, yDst, width, height, sourceBitmap, 0, 0, sourceBitmap._width, sourceBitmap._height, opacity);
        }

        /// <summary>Draws another bitmap stretched to a size.</summary>
        public void StretchImage(Point point, Bitmap sourceBitmap, Size size, ushort opacity = OpacityOpaque) =>
            StretchImage(point.X, point.Y, sourceBitmap, size.Width, size.Height, opacity);

        /// <summary>Draws a part of another bitmap stretched to a size.</summary>
        public void StretchImage(int xDst, int yDst, int widthDst, int heightDst, Bitmap bitmap, int xSrc, int ySrc, int widthSrc, int heightSrc, ushort opacity = OpacityOpaque)
        {
            ushort[] pixels = Pixels;
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            ushort[] source = bitmap.Pixels;
            if (widthDst <= 0 || heightDst <= 0 || widthSrc <= 0 || heightSrc <= 0 || opacity == 0) return;
            for (int row = 0; row < heightDst; row++)
            {
                int y = yDst + row;
                if (y < _clipTop || y >= _clipBottom) continue;
                int fromY = ySrc + (heightDst == heightSrc ? row : (int)((long)row * heightSrc / heightDst));
                if (fromY < 0 || fromY >= bitmap._height) continue;
                for (int column = 0; column < widthDst; column++)
                {
                    int x = xDst + column;
                    if (x < _clipLeft || x >= _clipRight) continue;
                    int fromX = xSrc + (widthDst == widthSrc ? column : (int)((long)column * widthSrc / widthDst));
                    if (fromX < 0 || fromX >= bitmap._width) continue;
                    ushort value = source[fromY * bitmap._width + fromX];
                    if (bitmap._keyed && value == bitmap._key) continue;
                    int at = y * _width + x;
                    pixels[at] = opacity >= OpacityOpaque ? value : Blend(pixels[at], value, opacity);
                }
            }
        }

        /// <summary>Fills a rectangle with copies of another bitmap.</summary>
        public void TileImage(int xDst, int yDst, Bitmap bitmap, int width, int height, ushort opacity = OpacityOpaque)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            for (int y = 0; y < height; y += bitmap._height)
                for (int x = 0; x < width; x += bitmap._width)
                    DrawImage(xDst + x, yDst + y, bitmap, 0, 0,
                        width - x < bitmap._width ? width - x : bitmap._width,
                        height - y < bitmap._height ? height - y : bitmap._height, opacity);
        }

        /// <summary>Fills a rectangle with copies of another bitmap.</summary>
        public void TileImage(Point point, Bitmap bitmap, Size size, ushort opacity = OpacityOpaque) =>
            TileImage(point.X, point.Y, bitmap, size.Width, size.Height, opacity);

        /// <summary>Draws a part of another bitmap turned clockwise around its center by an angle in degrees.
        /// The destination is a rectangle of the same size; each of its pixels takes the nearest pixel of the source.</summary>
        public void RotateImage(int angle, int xDst, int yDst, Bitmap bitmap, int xSrc, int ySrc, int width, int height, ushort opacity = OpacityOpaque)
        {
            ushort[] pixels = Pixels;
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            ushort[] source = bitmap.Pixels;
            angle %= 360;
            if (angle < 0) angle += 360;
            if (angle == 0) { DrawImage(xDst, yDst, bitmap, xSrc, ySrc, width, height, opacity); return; }
            if (width <= 0 || height <= 0 || opacity == 0) return;
            int sine = Sine(angle), cosine = Sine(angle + 90);
            // Twice the distance from the center, so that a center between two pixels stays a whole number.
            for (int row = 0; row < height; row++)
            {
                int y = yDst + row, dy = 2 * row - (height - 1);
                if (y < _clipTop || y >= _clipBottom) continue;
                for (int column = 0; column < width; column++)
                {
                    int x = xDst + column, dx = 2 * column - (width - 1);
                    if (x < _clipLeft || x >= _clipRight) continue;
                    // The pixel of the source that the rotation brings here.
                    int fromX = (dx * cosine + dy * sine + (width - 1) * 4096 + 4096) >> 13;
                    int fromY = (dy * cosine - dx * sine + (height - 1) * 4096 + 4096) >> 13;
                    if (fromX < 0 || fromX >= width || fromY < 0 || fromY >= height) continue;
                    fromX += xSrc; fromY += ySrc;
                    if (fromX < 0 || fromX >= bitmap._width || fromY < 0 || fromY >= bitmap._height) continue;
                    ushort value = source[fromY * bitmap._width + fromX];
                    if (bitmap._keyed && value == bitmap._key) continue;
                    int at = y * _width + x;
                    pixels[at] = opacity >= OpacityOpaque ? value : Blend(pixels[at], value, opacity);
                }
            }
        }

        /// <summary>Draws a part of another bitmap turned around its center.</summary>
        public void RotateImage(int angle, Point point, Bitmap bitmap, Rectangle rectangle, ushort opacity = OpacityOpaque) =>
            RotateImage(angle, point.X, point.Y, bitmap, rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, opacity);

        /// <summary>Draws another bitmap turned around its center.</summary>
        public void RotateImage(int angle, Point point, Bitmap bitmap, ushort opacity = OpacityOpaque)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            RotateImage(angle, point.X, point.Y, bitmap, 0, 0, bitmap._width, bitmap._height, opacity);
        }

        // The sine of an angle in degrees, times 4096 (Bhaskara's approximation, within 0.2 percent).
        private static int Sine(int degrees)
        {
            degrees %= 360;
            if (degrees < 0) degrees += 360;
            int sign = 1;
            if (degrees >= 180) { degrees -= 180; sign = -1; }
            int product = degrees * (180 - degrees);
            return sign * (4 * product * 4096 / (40500 - product));
        }

        /// <summary>Draws another bitmap stretched to a size while its four borders keep their thickness:
        /// the corners are copied, the sides are stretched along their length, the middle both ways.</summary>
        public void Scale9Image(int xDst, int yDst, int widthDst, int heightDst, Bitmap bitmap, int leftBorder, int topBorder, int rightBorder, int bottomBorder, ushort opacity = OpacityOpaque)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            int width = bitmap._width, height = bitmap._height;
            if (leftBorder < 0 || topBorder < 0 || rightBorder < 0 || bottomBorder < 0) throw new ArgumentOutOfRangeException(nameof(leftBorder));
            if (leftBorder + rightBorder > width || topBorder + bottomBorder > height || leftBorder + rightBorder > widthDst || topBorder + bottomBorder > heightDst)
            {
                StretchImage(xDst, yDst, widthDst, heightDst, bitmap, 0, 0, width, height, opacity); return;
            }
            int middle = width - leftBorder - rightBorder, center = height - topBorder - bottomBorder;
            int middleDst = widthDst - leftBorder - rightBorder, centerDst = heightDst - topBorder - bottomBorder;
            int rightSrc = width - rightBorder, bottomSrc = height - bottomBorder, rightDst = xDst + widthDst - rightBorder, bottomDst = yDst + heightDst - bottomBorder;
            StretchImage(xDst, yDst, leftBorder, topBorder, bitmap, 0, 0, leftBorder, topBorder, opacity);
            StretchImage(xDst + leftBorder, yDst, middleDst, topBorder, bitmap, leftBorder, 0, middle, topBorder, opacity);
            StretchImage(rightDst, yDst, rightBorder, topBorder, bitmap, rightSrc, 0, rightBorder, topBorder, opacity);
            StretchImage(xDst, yDst + topBorder, leftBorder, centerDst, bitmap, 0, topBorder, leftBorder, center, opacity);
            StretchImage(xDst + leftBorder, yDst + topBorder, middleDst, centerDst, bitmap, leftBorder, topBorder, middle, center, opacity);
            StretchImage(rightDst, yDst + topBorder, rightBorder, centerDst, bitmap, rightSrc, topBorder, rightBorder, center, opacity);
            StretchImage(xDst, bottomDst, leftBorder, bottomBorder, bitmap, 0, bottomSrc, leftBorder, bottomBorder, opacity);
            StretchImage(xDst + leftBorder, bottomDst, middleDst, bottomBorder, bitmap, leftBorder, bottomSrc, middle, bottomBorder, opacity);
            StretchImage(rightDst, bottomDst, rightBorder, bottomBorder, bitmap, rightSrc, bottomSrc, rightBorder, bottomBorder, opacity);
        }

        /// <summary>Draws another bitmap stretched to a size while its borders keep their thickness.</summary>
        public void Scale9Image(Rectangle destination, Bitmap bitmap, int leftBorder, int topBorder, int rightBorder, int bottomBorder, ushort opacity = OpacityOpaque) =>
            Scale9Image(destination.X, destination.Y, destination.Width, destination.Height, bitmap, leftBorder, topBorder, rightBorder, bottomBorder, opacity);

        // ---- image files ----

        /// <summary>The format of the bytes an image is created from.</summary>
        public enum BitmapImageType : byte
        {
            /// <summary>The bitmap format of the nanoFramework resources. Not implemented.</summary>
            NanoCLRBitmap = 0,
            /// <summary>GIF: the first image of the file. Pixels it marks transparent are black.</summary>
            Gif = 1,
            /// <summary>JPEG: baseline or extended sequential, gray or YCbCr. Progressive files are refused.</summary>
            Jpeg = 2,
            /// <summary>The Windows .bmp format: uncompressed, 8, 16, 24 or 32 bits a pixel.</summary>
            Bmp = 3
        }

        /// <summary>Creates a bitmap from the bytes of a .bmp, JPEG or GIF file.</summary>
        public Bitmap(byte[] imageData, BitmapImageType type)
        {
            if (imageData == null) throw new ArgumentNullException(nameof(imageData));
            if (type == BitmapImageType.Jpeg || type == BitmapImageType.Gif)
            {
                int decodedWidth, decodedHeight;
                _pixels = type == BitmapImageType.Jpeg
                    ? JpegDecoder.Decode(imageData, out decodedWidth, out decodedHeight)
                    : GifDecoder.Decode(imageData, out decodedWidth, out decodedHeight, out _);
                _width = decodedWidth; _height = decodedHeight; _clipRight = decodedWidth; _clipBottom = decodedHeight;
                return;
            }
            if (type != BitmapImageType.Bmp) throw new NotSupportedException("Images of the nanoFramework bitmap format are not decoded.");
            byte[] d = imageData;
            if (d.Length < 54 || d[0] != 'B' || d[1] != 'M') throw new ArgumentException("Not a .bmp file.");
            int data = Int(d, 10), header = Int(d, 14), width = Int(d, 18), height = Int(d, 22), bits = d[28] | (d[29] << 8), compression = Int(d, 30);
            bool bottomUp = height > 0;
            if (!bottomUp) height = -height;
            if (header < 40 || width <= 0 || height <= 0 || width > 4096 || height > 4096) throw new ArgumentException("Not a .bmp file of a size that can be decoded.");
            bool fields = compression == 3 && (bits == 16 || bits == 32);
            if ((compression != 0 && !fields) || (bits != 8 && bits != 16 && bits != 24 && bits != 32))
                throw new NotSupportedException("The .bmp file is compressed or has fewer than 8 bits a pixel.");
            int rowBytes = ((width * bits + 31) / 32) * 4, palette = 14 + header;
            // Masks follow the header for 16 bits a pixel: 5-6-5 when the green mask has six bits, else 5-5-5.
            bool green6 = bits == 16 && fields && d.Length >= palette + 12 && Int(d, palette + 4) == 0x07E0;
            if (data < palette || (long)data + (long)rowBytes * height > d.Length) throw new ArgumentException("The .bmp file is cut short.");
            if (bits == 8 && palette + 1024 > d.Length) throw new ArgumentException("The .bmp file is cut short.");
            _width = width; _height = height; _pixels = new ushort[width * height];
            _clipRight = width; _clipBottom = height;
            for (int row = 0; row < height; row++)
            {
                int from = data + (bottomUp ? height - 1 - row : row) * rowBytes, to = row * width;
                for (int x = 0; x < width; x++)
                {
                    int red, green, blue;
                    if (bits == 8) { int entry = palette + d[from + x] * 4; blue = d[entry]; green = d[entry + 1]; red = d[entry + 2]; }
                    else if (bits == 16)
                    {
                        int value = d[from + 2 * x] | (d[from + 2 * x + 1] << 8);
                        blue = (value & 0x1F) << 3;
                        if (green6) { green = ((value >> 5) & 0x3F) << 2; red = ((value >> 11) & 0x1F) << 3; }
                        else { green = ((value >> 5) & 0x1F) << 3; red = ((value >> 10) & 0x1F) << 3; }
                    }
                    else { int at = from + x * (bits / 8); blue = d[at]; green = d[at + 1]; red = d[at + 2]; }
                    _pixels[to + x] = (ushort)(((red & 0xF8) << 8) | ((green & 0xFC) << 3) | (blue >> 3));
                }
            }
        }

        private static int Int(byte[] d, int at) => d[at] | (d[at + 1] << 8) | (d[at + 2] << 16) | (d[at + 3] << 24);

        // ---- text ----

        /// <summary>Draws a text in one line; x and y are the top left of the line.</summary>
        public void DrawText(string text, Font font, Color color, int x, int y)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (font == null) throw new ArgumentNullException(nameof(font));
            font.Draw(this, text, 0, text.Length, x, y, DisplayControl.Pixel(color));
        }

        /// <summary>Draws a text in one line.</summary>
        public void DrawText(string text, Font font, Color color, Point point) => DrawText(text, font, color, point.X, point.Y);

        /// <summary>Draws one character.</summary>
        public void DrawChar(ushort c, int x, int y, Color color, Font font)
        {
            if (font == null) throw new ArgumentNullException(nameof(font));
            font.Draw(this, (char)c, x, y, DisplayControl.Pixel(color));
        }

        /// <summary>Draws a text in a rectangle, line by line, with the options of DrawTextOptions: wrapping at words,
        /// alignment, and whether the height limits the text. Returns whether all of the text fitted; if not, 'text'
        /// becomes the rest. The two starts are where the text begins inside the rectangle and, on return, where it ended.
        /// The ellipsis options are not applied.</summary>
        public bool DrawTextInRect(ref string text, ref int xRelStart, ref int yRelStart, int x, int y, int width, int height, uint dtFlags, Color color, Font font)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (font == null) throw new ArgumentNullException(nameof(font));
            _ = Pixels;
            return font.Layout(this, DisplayControl.Pixel(color), ref text, ref xRelStart, ref yRelStart, x, y, width, height, dtFlags, out _, out _);
        }

        /// <summary>Draws a text in a rectangle.</summary>
        public void DrawTextInRect(string text, int x, int y, int width, int height, uint dtFlags, Color color, Font font)
        {
            int xRelStart = 0, yRelStart = 0;
            DrawTextInRect(ref text, ref xRelStart, ref yRelStart, x, y, width, height, dtFlags, color, font);
        }

        /// <summary>Draws a text in a rectangle.</summary>
        public void DrawTextInRect(string text, Rectangle rectangle, uint dtFlags, Color color, Font font) =>
            DrawTextInRect(text, rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, dtFlags, color, font);

        internal void Plot(int x, int y, ushort value) => Plot(Pixels, x, y, value, OpacityOpaque);

        // ---- the drawing itself ----

        private struct Brush
        {
            public readonly ushort Opacity;
            public readonly bool Solid;
            public readonly ushort Color;
            private readonly int _red, _green, _blue, _redTo, _greenTo, _blueTo, _x, _y, _dx, _dy;
            private readonly long _length;

            public Brush(Color start, int x, int y, Color end, int xEnd, int yEnd, ushort opacity)
            {
                Opacity = opacity; Color = DisplayControl.Pixel(start);
                _red = start.R; _green = start.G; _blue = start.B; _redTo = end.R; _greenTo = end.G; _blueTo = end.B;
                _x = x; _y = y; _dx = xEnd - x; _dy = yEnd - y; _length = (long)_dx * _dx + (long)_dy * _dy;
                Solid = _length == 0 || (_red == _redTo && _green == _greenTo && _blue == _blueTo);
            }

            // The start color at and before the start point, the end color at and after the end point,
            // and in between by how far the pixel lies along the line from one to the other.
            public ushort At(int x, int y)
            {
                long along = (long)(x - _x) * _dx + (long)(y - _y) * _dy;
                int part = along <= 0 ? 0 : along >= _length ? 256 : (int)(along * 256 / _length);
                int red = _red + (_redTo - _red) * part / 256, green = _green + (_greenTo - _green) * part / 256, blue = _blue + (_blueTo - _blue) * part / 256;
                return (ushort)(((red & 0xF8) << 8) | ((green & 0xFC) << 3) | (blue >> 3));
            }
        }

        // A rectangle whose corners are quarters of an ellipse; with radii of half the sides it is an ellipse.
        // The outline lies inside the rectangle; what is inside the outline is filled unless the brush opacity is 0.
        private void Shape(int x, int y, int width, int height, int xRadius, int yRadius, ushort outline, int thickness, ref Brush brush)
        {
            ushort[] pixels = Pixels;
            if (thickness < 0) thickness = 0;
            int innerWidth = width - 2 * thickness, innerHeight = height - 2 * thickness;
            int innerXRadius = xRadius > thickness ? xRadius - thickness : 0, innerYRadius = yRadius > thickness ? yRadius - thickness : 0;
            for (int row = 0; row < height; row++)
            {
                int line = y + row;
                if (line < _clipTop || line >= _clipBottom) continue;
                int inset = Inset(row, height, xRadius, yRadius);
                int left = x + inset, right = x + width - 1 - inset;
                if (thickness == 0) { Fill(pixels, left, right, line, ref brush); continue; }
                if (innerWidth <= 0 || row < thickness || row >= height - thickness)
                {
                    Span(pixels, left, right, line, outline, OpacityOpaque); continue;
                }
                int innerInset = Inset(row - thickness, innerHeight, innerXRadius, innerYRadius);
                int innerLeft = x + thickness + innerInset, innerRight = x + width - 1 - thickness - innerInset;
                if (innerLeft < left + 1) innerLeft = left + 1;
                if (innerRight > right - 1) innerRight = right - 1;
                if (innerLeft > innerRight) { Span(pixels, left, right, line, outline, OpacityOpaque); continue; }
                Span(pixels, left, innerLeft - 1, line, outline, OpacityOpaque);
                Span(pixels, innerRight + 1, right, line, outline, OpacityOpaque);
                Fill(pixels, innerLeft, innerRight, line, ref brush);
            }
        }

        // How far a row of a rounded shape starts from the side of its rectangle.
        private static int Inset(int row, int height, int xRadius, int yRadius)
        {
            if (xRadius <= 0 || yRadius <= 0) return 0;
            int away = row < yRadius ? yRadius - row : row > height - 1 - yRadius ? row - (height - 1 - yRadius) : 0;
            if (away == 0) return 0;
            if (away >= yRadius) return xRadius;
            long square = (long)xRadius * xRadius * ((long)yRadius * yRadius - (long)away * away);
            long root = 0;
            for (long bit = 1L << 30; bit != 0; bit >>= 1)
            {
                long next = root | bit;
                if (next * next <= square) root = next;
            }
            // Rounded to the nearest pixel.
            return xRadius - (int)((2 * root + yRadius) / (2 * yRadius));
        }

        private void Fill(ushort[] pixels, int left, int right, int line, ref Brush brush)
        {
            if (brush.Opacity == 0) return;
            if (brush.Solid) { Span(pixels, left, right, line, brush.Color, brush.Opacity); return; }
            if (line < _clipTop || line >= _clipBottom) return;
            if (left < _clipLeft) left = _clipLeft;
            if (right >= _clipRight) right = _clipRight - 1;
            for (int at = line * _width + left, x = left; x <= right; x++, at++)
            {
                ushort value = brush.At(x, line);
                pixels[at] = brush.Opacity >= OpacityOpaque ? value : Blend(pixels[at], value, brush.Opacity);
            }
        }

        private void Span(ushort[] pixels, int left, int right, int line, ushort value, int opacity)
        {
            if (line < _clipTop || line >= _clipBottom || opacity <= 0) return;
            if (left < _clipLeft) left = _clipLeft;
            if (right >= _clipRight) right = _clipRight - 1;
            int at = line * _width + left;
            if (opacity >= OpacityOpaque) for (int x = left; x <= right; x++) pixels[at++] = value;
            else for (int x = left; x <= right; x++, at++) pixels[at] = Blend(pixels[at], value, opacity);
        }

        private void Plot(ushort[] pixels, int x, int y, ushort value, int opacity)
        {
            if (x < _clipLeft || x >= _clipRight || y < _clipTop || y >= _clipBottom) return;
            pixels[y * _width + x] = value;
        }

        // Pixels hold red in the five high bits, green in the six middle bits and blue in the five low bits.
        private static ushort Blend(ushort under, ushort over, int opacity)
        {
            int low = under & 0x1F, middle = (under >> 5) & 0x3F, high = under >> 11;
            low += (((over & 0x1F) - low) * opacity) >> 8;
            middle += ((((over >> 5) & 0x3F) - middle) * opacity) >> 8;
            high += (((over >> 11) - high) * opacity) >> 8;
            return (ushort)((high << 11) | (middle << 5) | low);
        }

        private static Color FromPixel(ushort value)
        {
            int blue = value & 0x1F, green = (value >> 5) & 0x3F, red = value >> 11;
            return Color.FromArgb((red << 3) | (red >> 2), (green << 2) | (green >> 4), (blue << 3) | (blue >> 2));
        }
    }
}
