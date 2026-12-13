// Copyright (c) NilWires Sp. z o.o.
// Licensed under the MIT license. See the LICENSE file in the project root.
//
// The public members follow nanoFramework.UI.DisplayControl of .NET nanoFramework. There the display is
// driven by C++ code in the firmware; here the generic driver protocol (the command tables of a
// GraphicDriver, the address window, the pixel stream) is managed code over SpiDevice and GpioPin.

using System;
using System.Device.Gpio;
using System.Device.Spi;
using System.Drawing;
using System.Threading;

namespace nanoFramework.UI
{
    /// <summary>Initializes a display behind a generic graphic driver and writes pixels to it.</summary>
    public static class DisplayControl
    {
        // Pixels go to the display in pieces of this many bytes, so that a write of any size needs one buffer.
        // One SPI write is limited by the platform: 4092 bytes on the ESP32, 512 on the nRF54L15.
#if NILFRAMEWORK_ESP32
        private const int TransferBytes = 4092;
#elif NILFRAMEWORK_NRF54L15
        private const int TransferBytes = 512;
#else
        private const int TransferBytes = 4096;
#endif

        private static SpiDevice _spi;
        private static GpioController _gpio;
        private static GpioPin _dataCommand, _reset, _backLight;
        private static GraphicDriver _driver;
        private static ScreenConfiguration _screen;
        private static int _longerSide, _shorterSide, _width, _height, _bitsPerPixel;
        private static DisplayOrientation _orientation;
        private static uint _maximumBufferSize;
        private static readonly byte[] _one = new byte[1];
        private static readonly byte[] _window = new byte[4];
        private static readonly ushort[] _point = new ushort[1];
        private static byte[] _transfer;

        /// <summary>Gets the size in bytes that was asked for at initialization.</summary>
        public static uint MaximumBufferSize { get => _maximumBufferSize; internal set => _maximumBufferSize = value; }

        /// <summary>Gets the longer side of the display in pixels.</summary>
        public static int LongerSide { get { Ready(); return _longerSide; } }

        /// <summary>Gets the shorter side of the display in pixels.</summary>
        public static int ShorterSide { get { Ready(); return _shorterSide; } }

        /// <summary>Gets the width of the display in its current orientation.</summary>
        public static int ScreenWidth { get { Ready(); return _width; } }

        /// <summary>Gets the height of the display in its current orientation.</summary>
        public static int ScreenHeight { get { Ready(); return _height; } }

        /// <summary>Gets the number of bits of a pixel on the display.</summary>
        public static int BitsPerPixel { get { Ready(); return _bitsPerPixel; } }

        /// <summary>Gets the current orientation.</summary>
        public static DisplayOrientation Orientation { get { Ready(); return _orientation; } }

        /// <summary>Opens the SPI display and runs the initialization sequence of its driver.</summary>
        /// <param name="spi">The bus and the pins of the display. A reset or backlight pin of -1 is not used.</param>
        /// <param name="screen">The visible area and the driver of the display controller.</param>
        /// <param name="bufferSize">Kept for compatibility; returned unchanged.</param>
        /// <returns>The buffer size.</returns>
        public static uint Initialize(SpiConfiguration spi, ScreenConfiguration screen, uint bufferSize = 20 * 1024)
        {
            // In nanoFramework a firmware image carries one driver; here a project names it with NilFrameworkDisplayDriver.
            if (screen.GraphicDriver == null) screen.GraphicDriver = DefaultDriver;
            if (screen.GraphicDriver == null) throw new ArgumentNullException(nameof(screen), "A graphic driver is required: give one to ScreenConfiguration or set NilFrameworkDisplayDriver in the project.");
            if (screen.GraphicDriver.BitsPerPixel != 0 && screen.GraphicDriver.BitsPerPixel != 16)
                throw new NotSupportedException("Only displays with 16 bits per pixel are supported.");
            if (screen.GraphicDriver.SetWindowType != SetWindowType.X16bitsY16Bit)
                throw new NotSupportedException("Only drivers with a 16-bit address window are supported.");
            if (screen.Width == 0 || screen.Height == 0) throw new ArgumentOutOfRangeException(nameof(screen));
            if (spi.DataCommand < 0) throw new ArgumentOutOfRangeException(nameof(spi));
            Close();
            try
            {
                // 40 MHz as in nanoFramework, or the fastest clock the bus of this board offers.
                int clock = SpiDevice.GetBusInfo(spi.SpiBus).MaxClockFrequency;
                if (clock > _clockLimit) clock = _clockLimit;
                _spi = new SpiDevice(new SpiConnectionSettings(spi.SpiBus, spi.ChipSelect) { ClockFrequency = clock, Mode = SpiMode.Mode0 });
                _gpio = new GpioController();
                _dataCommand = _gpio.OpenPin(spi.DataCommand, PinMode.Output);
                if (spi.BackLight >= 0) _backLight = _gpio.OpenPin(spi.BackLight, PinMode.Output);
                if (spi.Reset >= 0)
                {
                    _reset = _gpio.OpenPin(spi.Reset, PinMode.Output);
                    _reset.Write(PinValue.Low); Thread.Sleep(100);
                    _reset.Write(PinValue.High); Thread.Sleep(100);
                }
                _driver = screen.GraphicDriver; _screen = screen;
                _longerSide = screen.Width > screen.Height ? screen.Width : screen.Height;
                _shorterSide = screen.Width > screen.Height ? screen.Height : screen.Width;
                _bitsPerPixel = 16;
                _transfer = new byte[TransferBytes];
                Process(_driver.InitializationSequence);
                if (!ApplyOrientation(_driver.DefaultOrientation))
                {
                    // A driver without a table for its default orientation shows the area as it was described.
                    _orientation = _driver.DefaultOrientation; _width = screen.Width; _height = screen.Height;
                }
                if (_backLight != null) _backLight.Write(PinValue.High);
            }
            catch
            {
                Close();
                throw;
            }
            MaximumBufferSize = bufferSize;
            return bufferSize;
        }

        /// <summary>I2C displays are not supported.</summary>
        public static uint Initialize(I2cConfiguration i2c, ScreenConfiguration screen, uint bufferSize = 20 * 1024)
            => throw new NotSupportedException("Displays on I2C are not supported.");

        /// <summary>Changes the orientation, when the driver has a table for it.</summary>
        /// <returns>False when the driver cannot show this orientation.</returns>
        public static bool ChangeOrientation(DisplayOrientation orientation)
        {
            Ready();
            bool changed = ApplyOrientation(orientation);
            // The bitmap of the whole screen has the old sides.
            if (changed && _fullScreen != null) { _fullScreen.Dispose(); _fullScreen = null; }
            return changed;
        }

        /// <summary>Fills the display with black, or runs the driver's own clear sequence.</summary>
        public static void Clear()
        {
            Ready();
            if (_driver.Clear != null) { Process(_driver.Clear); return; }
            SetWindow(0, 0, _width - 1, _height - 1);
            Command(_driver.MemoryWrite);
            for (int i = 0; i < _transfer.Length; i++) _transfer[i] = 0;
            for (int left = _width * _height * 2; left > 0;)
            {
                int now = left < _transfer.Length ? left : _transfer.Length;
                _spi.Write(new SpanByte(_transfer, 0, now)); left -= now;
            }
        }

        /// <summary>Writes one pixel.</summary>
        public static void WritePoint(ushort x, ushort y, ushort color)
        {
            _point[0] = color;
            Write(x, y, 1, 1, _point);
        }

        /// <summary>Writes one pixel.</summary>
        public static void WritePoint(ushort x, ushort y, Color color)
        {
            _point[0] = Pixel(color);
            Write(x, y, 1, 1, _point);
        }

        /// <summary>Writes a rectangle of pixels, row by row, each pixel a 16-bit value with red in the five high bits, green in the six middle bits and blue in the five low bits.</summary>
        public static void Write(ushort x, ushort y, ushort width, ushort height, ushort[] colors)
        {
            Ready();
            if (colors == null) throw new ArgumentNullException(nameof(colors));
            if (width == 0 || height == 0) return;
            if (x + width > _width || y + height > _height) throw new ArgumentOutOfRangeException(nameof(width));
            int count = width * height;
            if (colors.Length < count) throw new ArgumentException("The array holds fewer pixels than the rectangle.", nameof(colors));
            SetWindow(x, y, x + width - 1, y + height - 1);
            Command(_driver.MemoryWrite);
            // The display takes the high byte of a pixel first.
            for (int sent = 0; sent < count;)
            {
                int pixels = count - sent, room = _transfer.Length / 2;
                if (pixels > room) pixels = room;
                for (int i = 0, at = 0; i < pixels; i++)
                {
                    ushort color = colors[sent + i];
                    _transfer[at++] = (byte)(color >> 8); _transfer[at++] = (byte)color;
                }
                _spi.Write(new SpanByte(_transfer, 0, pixels * 2)); sent += pixels;
            }
        }

        /// <summary>Writes a rectangle of pixels.</summary>
        public static void Write(ushort x, ushort y, ushort width, ushort height, Color[] colors)
        {
            if (colors == null) throw new ArgumentNullException(nameof(colors));
            ushort[] colorsToDraw = new ushort[colors.Length];
            for (int i = 0; i < colors.Length; i++) colorsToDraw[i] = Pixel(colors[i]);
            Write(x, y, width, height, colorsToDraw);
        }

        /// <summary>Fills a rectangle with one color without allocating an array of its size.</summary>
        public static void Fill(ushort x, ushort y, ushort width, ushort height, Color color)
        {
            Ready();
            if (width == 0 || height == 0) return;
            if (x + width > _width || y + height > _height) throw new ArgumentOutOfRangeException(nameof(width));
            ushort value = Pixel(color);
            SetWindow(x, y, x + width - 1, y + height - 1);
            Command(_driver.MemoryWrite);
            for (int i = 0; i < _transfer.Length; i += 2) { _transfer[i] = (byte)(value >> 8); _transfer[i + 1] = (byte)value; }
            for (int left = width * height * 2; left > 0;)
            {
                int now = left < _transfer.Length ? left : _transfer.Length;
                _spi.Write(new SpanByte(_transfer, 0, now)); left -= now;
            }
        }

        internal static bool IsReady => _spi != null;

        // The pixel a color becomes: red in the five high bits, green in the six middle bits, blue in the five low
        // bits, which is what the display shows as that color and what the firmware of nanoFramework keeps in a bitmap.
        // Color.ToBgr565 gives the other order; values made with it show red and blue exchanged.
        internal static ushort Pixel(Color color) => (ushort)(((color.R & 0xF8) << 8) | ((color.G & 0xFC) << 3) | (color.B >> 3));

        private static int _clockLimit = 40_000_000;

        /// <summary>Gets or sets the highest SPI clock Initialize may choose, 40 MHz unless set. Long or loose wires
        /// to a display need less. Not part of the nanoFramework class.</summary>
        public static int MaximumClockFrequency
        {
            get => _clockLimit;
            set { if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value)); _clockLimit = value; }
        }

        private static Bitmap _fullScreen;

        /// <summary>Gets a bitmap of the size of the screen, created at first use, or null if the size given
        /// at initialization does not hold it. It takes two bytes a pixel from the managed heap.</summary>
        public static Bitmap FullScreen
        {
            get
            {
                if (!IsFullScreenBufferAvailable) return null;
                if (_fullScreen == null) _fullScreen = new Bitmap(ScreenWidth, ScreenHeight);
                return _fullScreen;
            }
        }

        /// <summary>Gets whether the buffer size given at initialization holds a bitmap of the whole screen.</summary>
        public static bool IsFullScreenBufferAvailable => (uint)(ScreenWidth * ScreenHeight * 2) <= MaximumBufferSize;

        private static GraphicDriver DefaultDriver =>
#if NILFRAMEWORK_DISPLAY_ILI9341
            GraphicDrivers.Ili9341.GraphicDriver;
#elif NILFRAMEWORK_DISPLAY_ILI9342
            GraphicDrivers.Ili9342.GraphicDriver;
#elif NILFRAMEWORK_DISPLAY_ST7735
            GraphicDrivers.St7735.GraphicDriver;
#elif NILFRAMEWORK_DISPLAY_ST7789
            GraphicDrivers.St7789.GraphicDriver;
#elif NILFRAMEWORK_DISPLAY_GC9A01
            GraphicDrivers.Gc9A01.GraphicDriver;
#else
            null;
#endif

        // A rectangle of a larger image: 'stride' pixels a row, the first pixel at 'offset'.
        internal static void WriteRegion(int x, int y, int width, int height, ushort[] source, int offset, int stride)
        {
            Ready();
            if (width <= 0 || height <= 0) return;
            if (x < 0 || y < 0 || x + width > _width || y + height > _height) throw new ArgumentOutOfRangeException(nameof(width));
            SetWindow(x, y, x + width - 1, y + height - 1);
            Command(_driver.MemoryWrite);
            int at = 0;
            for (int row = 0; row < height; row++)
            {
                int from = offset + row * stride;
                for (int i = 0; i < width; i++)
                {
                    ushort color = source[from + i];
                    _transfer[at++] = (byte)(color >> 8); _transfer[at++] = (byte)color;
                    if (at == _transfer.Length) { _spi.Write(new SpanByte(_transfer, 0, at)); at = 0; }
                }
            }
            if (at > 0) _spi.Write(new SpanByte(_transfer, 0, at));
        }

        private static void Ready()
        {
            if (_spi == null) throw new InvalidOperationException("The display is not initialized.");
        }

        /// <summary>Releases the SPI device and the pins of the display. Not part of the nanoFramework class.</summary>
        public static void Close()
        {
            if (_spi != null) _spi.Dispose();
            if (_dataCommand != null) _dataCommand.Dispose();
            if (_reset != null) _reset.Dispose();
            if (_backLight != null) _backLight.Dispose();
            if (_gpio != null) _gpio.Dispose();
            if (_fullScreen != null) { _fullScreen.Dispose(); _fullScreen = null; }
            _spi = null; _dataCommand = null; _reset = null; _backLight = null; _gpio = null; _driver = null; _transfer = null;
        }

        private static bool ApplyOrientation(DisplayOrientation orientation)
        {
            byte[] table; bool landscape;
            switch (orientation)
            {
                case DisplayOrientation.Portrait: table = _driver.OrientationPortrait; landscape = false; break;
                case DisplayOrientation.Portrait180: table = _driver.OrientationPortrait180; landscape = false; break;
                case DisplayOrientation.Landscape: table = _driver.OrientationLandscape; landscape = true; break;
                case DisplayOrientation.Landscape180: table = _driver.OrientationLandscape180; landscape = true; break;
                default: return false;
            }
            if (table == null) return false;
            Process(table);
            _orientation = orientation;
            _width = landscape ? _longerSide : _shorterSide;
            _height = landscape ? _shorterSide : _longerSide;
            return true;
        }

        // A table is a list of entries. Command, n, the command byte and its n - 1 parameters; or Sleep, t:
        // a pause of t times 10 ms.
        private static void Process(byte[] table)
        {
            if (table == null) return;
            for (int at = 0; at + 1 < table.Length;)
            {
                byte kind = table[at++], size = table[at++];
                if (kind == (byte)GraphicDriverCommandType.Sleep) Thread.Sleep(size * 10);
                else if (kind == (byte)GraphicDriverCommandType.Command)
                {
                    if (size == 0 || at + size > table.Length) throw new ArgumentException("The command table of the graphic driver is malformed.");
                    Command(table[at]);
                    if (size > 1) _spi.Write(new SpanByte(table, at + 1, size - 1));
                    at += size;
                }
                else throw new ArgumentException("The command table of the graphic driver is malformed.");
            }
        }

        private static void Command(byte command)
        {
            _one[0] = command;
            _dataCommand.Write(PinValue.Low);
            _spi.Write(new SpanByte(_one));
            _dataCommand.Write(PinValue.High);
        }

        private static void SetWindow(int x1, int y1, int x2, int y2)
        {
            x1 += _screen.X; x2 += _screen.X; y1 += _screen.Y; y2 += _screen.Y;
            Command(_driver.SetColumnAddress);
            _window[0] = (byte)(x1 >> 8); _window[1] = (byte)x1; _window[2] = (byte)(x2 >> 8); _window[3] = (byte)x2;
            _spi.Write(new SpanByte(_window));
            Command(_driver.SetRowAddress);
            _window[0] = (byte)(y1 >> 8); _window[1] = (byte)y1; _window[2] = (byte)(y2 >> 8); _window[3] = (byte)y2;
            _spi.Write(new SpanByte(_window));
        }
    }
}
