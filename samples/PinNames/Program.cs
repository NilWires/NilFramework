using System;
using System.Device.Gpio;
using NilFramework.Hardware;

namespace NilFramework.Samples.PinNames;

// Model fixture: only OutputPin is permitted by its native adapter. This is not
// an automatic board LED assignment or a wiring-free hardware test.
public static class Program
{
#if NILFRAMEWORK_STM32
    private const int OutputPin = Pins.PA5;
    private const int DeniedPin = Pins.PA13;
#elif NILFRAMEWORK_RP2354
    private const int OutputPin = Pins.GPIO25;
    private const int DeniedPin = Pins.GPIO26;
#elif NILFRAMEWORK_ESP32
    private const int OutputPin = Pins.GPIO8;
    private const int DeniedPin = Pins.GPIO9;
#elif NILFRAMEWORK_NRF54L15
    private const int OutputPin = Pins.P2_09;
    private const int DeniedPin = Pins.P2_10;
#endif
    public static int Run()
    {
        using var gpio = new GpioController();
        using (var output = gpio.OpenPin(OutputPin, PinMode.Output))
        {
            output.Write(PinValue.High);GC.Collect();
            if (output.Read() != PinValue.High || output.PinNumber != OutputPin) return 1;
            output.Write(PinValue.Low);
            if (output.Read() != PinValue.Low) return 2;
        }
        try { using var denied = gpio.OpenPin(DeniedPin, PinMode.Output); }
        catch (InvalidOperationException) { return 255; }
        return 3;
    }
}
