using System;
using System.Runtime.InteropServices;

namespace nanoFramework.Hardware.Esp32;

// Numeric IDs follow the NF public API. The board must advertise the route;
// an enum value alone does not promise an installed peripheral or driver.
public enum DeviceFunction
{
    I2S1_MCK = 393472,
    I2S1_BCK = 393473,
    I2S1_WS = 393474,
    I2S1_DATA_OUT = 393475,
    I2S1_MDATA_IN = 393476,
    I2S2_MCK = 393728,
    I2S2_BCK = 393729,
    I2S2_WS = 393730,
    I2S2_DATA_OUT = 393731,
    I2S2_MDATA_IN = 393732,
    SPI1_MOSI = 65792,
    SPI1_MISO = 65793,
    SPI1_CLOCK = 65794,
    SPI2_MOSI = 66048,
    SPI2_MISO = 66049,
    SPI2_CLOCK = 66050,
    I2C1_DATA = 131328,
    I2C1_CLOCK = 131329,
    I2C2_DATA = 131584,
    I2C2_CLOCK = 131585,
    COM1_TX = 196864,
    COM1_RX = 196865,
    COM1_RTS = 196866,
    COM1_CTS = 196867,
    COM2_TX = 197120,
    COM2_RX = 197121,
    COM2_RTS = 197122,
    COM2_CTS = 197123,
    COM3_TX = 197376,
    COM3_RX = 197377,
    COM3_RTS = 197378,
    COM3_CTS = 197379,
    COM4_TX = 197632,
    COM4_RX = 197633,
    COM4_RTS = 197634,
    COM4_CTS = 197635,
    PWM1 = 262400,
    PWM2 = 262656,
    PWM3 = 262912,
    PWM4 = 263168,
    PWM5 = 263424,
    PWM6 = 263680,
    PWM7 = 263936,
    PWM8 = 264192,
    PWM9 = 264448,
    PWM10 = 264704,
    PWM11 = 264960,
    PWM12 = 265216,
    PWM13 = 265472,
    PWM14 = 265728,
    PWM15 = 265984,
    PWM16 = 266240,
    ADC1_CH0 = 327936,
    ADC1_CH1 = 327937,
    ADC1_CH2 = 327938,
    ADC1_CH3 = 327939,
    ADC1_CH4 = 327940,
    ADC1_CH5 = 327941,
    ADC1_CH6 = 327942,
    ADC1_CH7 = 327943,
    ADC1_CH8 = 327944,
    ADC1_CH9 = 327945,
    ADC1_CH10 = 327946,
    ADC1_CH11 = 327947,
    ADC1_CH12 = 327948,
    ADC1_CH13 = 327949,
    ADC1_CH14 = 327950,
    ADC1_CH15 = 327951,
    ADC1_CH16 = 327952,
    ADC1_CH17 = 327953,
    ADC1_CH18 = 327954,
    ADC1_CH19 = 327955,
}

public class Configuration
{
    public static void SetPinFunction(int pin, DeviceFunction value)
    {
        if (pin < 0)
            throw new ArgumentOutOfRangeException(nameof(pin));
        Check(Route(value, pin, 1));
    }

    public static int GetFunctionPin(DeviceFunction function)
    {
        int pin = Route(function, 0, 0);
        Check(pin);
        return pin;
    }

    private static int Route(DeviceFunction function, int pin, int write)
    {
        int family = (int)function >> 16;
        return family == 1 || family == 2 ? Bus((int)function, pin, write)
            : family == 3 ? Uart((int)function, pin, write)
            : family == 4 || family == 5 ? Analog((int)function, pin, write)
            : family == 6 ? Audio((int)function, pin, write)
            : throw new NotSupportedException("This device function has no installed route provider.");
    }

    private static void Check(int status)
    {
        if (status == -6)
            throw new NotSupportedException("The board does not advertise this route.");
        if (status == -2)
            throw new ArgumentException("Invalid pin or route.");
        if (status < -1)
            throw new InvalidOperationException("Route is unavailable or in use.");
    }

    [DllImport("nilframework", EntryPoint = "hex_i2s_function", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Audio(int function, int pin, int write);

    [DllImport("nilframework", EntryPoint = "hex_esp32_bus_function", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Bus(int function, int pin, int write);

    [DllImport("nilframework", EntryPoint = "hex_esp32_analog_function", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Analog(int function, int pin, int write);

    [DllImport("nilframework", EntryPoint = "hex_esp32_uart_function", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Uart(int function, int pin, int write);
}
