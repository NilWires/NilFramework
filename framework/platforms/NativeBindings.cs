// Shared native ABI for platform backends and model harnesses.

using System;
using System.Runtime.InteropServices;

namespace System.Device.Gpio
{
    internal static partial class GpioNative
    {
        [DllImport("nilframework", EntryPoint = "hex_gpio_count", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Count();

        [DllImport("nilframework", EntryPoint = "hex_gpio_open", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Open(int pin, int mode);

        [DllImport("nilframework", EntryPoint = "hex_gpio_close", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Close(int pin);

        [DllImport("nilframework", EntryPoint = "hex_gpio_read", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Read(int pin);

        [DllImport("nilframework", EntryPoint = "hex_gpio_write", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Write(int pin, int value);

        [DllImport("nilframework", EntryPoint = "hex_gpio_mode", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Mode(int pin, int mode);

        [DllImport("nilframework", EntryPoint = "hex_gpio_supported", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Supported(int pin, int mode);

        [DllImport("nilframework", EntryPoint = "hex_gpio_irq_configure", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int Irq(int pin, int events);
    }
}

namespace System.Device.Spi
{
    public partial class SpiDevice
    {
        [DllImport("nilframework", EntryPoint = "hex_spi_info", CallingConvention = CallingConvention.Cdecl)]
        private static extern int BusInfo(int bus, int field);

        [DllImport("nilframework", EntryPoint = "hex_spi_open", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Open(
            int bus,
            int cs,
            int clock,
            int mode,
            int flow,
            int bits,
            int active,
            int configuration
        );

        [DllImport("nilframework", EntryPoint = "hex_spi_close", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Close(int handle);

        [DllImport("nilframework", EntryPoint = "hex_spi_transfer", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Transfer8(
            int handle,
            byte[] write,
            int writeOffset,
            int writeLength,
            byte[] read,
            int readOffset,
            int readLength,
            int operation,
            int bits
        );

        [DllImport("nilframework", EntryPoint = "hex_spi_transfer", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Transfer16(
            int handle,
            ushort[] write,
            int writeOffset,
            int writeLength,
            ushort[] read,
            int readOffset,
            int readLength,
            int operation,
            int bits
        );

        [DllImport("nilframework", EntryPoint = "hex_managed_spi_start", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Start8(
            int handle,
            byte[] write,
            int wo,
            int wc,
            byte[] read,
            int ro,
            int rc,
            int operation,
            int bits
        );

        [DllImport("nilframework", EntryPoint = "hex_managed_spi_start", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Start16(
            int handle,
            ushort[] write,
            int wo,
            int wc,
            ushort[] read,
            int ro,
            int rc,
            int operation,
            int bits
        );
    }
}

namespace System.Device.I2c
{
    public partial class I2cDevice
    {
        [DllImport("nilframework", EntryPoint = "hex_i2c_open", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Open(int bus, int address, int speed);

        [DllImport("nilframework", EntryPoint = "hex_i2c_close", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Close(int handle);

        [DllImport("nilframework", EntryPoint = "hex_i2c_transfer", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NativeTransfer(
            int handle,
            byte[] write,
            int writeOffset,
            int writeLength,
            byte[] read,
            int readOffset,
            int readLength,
            int operation,
            ref int transferred
        );

        [DllImport("nilframework", EntryPoint = "hex_managed_i2c_start", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NativeStart(
            int handle,
            byte[] write,
            int wo,
            int wc,
            byte[] read,
            int ro,
            int rc,
            int operation
        );
    }
}

namespace NilFramework.Devices
{
    public sealed partial class DeviceOperation
    {
        [DllImport("nilframework", EntryPoint = "hex_managed_async_poll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NativePoll(int ticket, ref int state, ref int result, ref int count);

        [DllImport(
            "nilframework",
            EntryPoint = "hex_managed_async_cancel",
            CallingConvention = CallingConvention.Cdecl
        )]
        private static extern int NativeCancel(int ticket);

        [DllImport(
            "nilframework",
            EntryPoint = "hex_managed_async_release",
            CallingConvention = CallingConvention.Cdecl
        )]
        private static extern int NativeRelease(int ticket);
    }
}

namespace System.Device
{
    public static partial class DelayHelper
    {
        [DllImport("nilframework", EntryPoint = "hex_delay_microseconds", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Delay(int microseconds, int allowThreadYield);
    }
}

namespace NilFramework.Scheduling
{
    public static partial class Scheduler
    {
        [DllImport("nilframework", EntryPoint = "hex_clock_ticks", CallingConvention = CallingConvention.Cdecl)]
        private static extern long Clock();

        [DllImport("nilframework", EntryPoint = "hex_gpio_irq_poll_timed", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Poll(out int pin, out int edge, out int generation, out long timestamp);

        [DllImport("nilframework", EntryPoint = "hex_gpio_irq_dropped", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Dropped();
    }
}
