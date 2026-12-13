using System.Device;
using System.Device.Gpio;
using NilFramework.Hardware;

namespace NilFramework.Samples.GpioBlink;

// Olimex RP2350-PICO2-XL: GPIO25 -> 2.2k resistor -> green LED -> GND.
// Keep the managed pin open between calls; disposing it would release the pad.
public static class Program
{
    private const int LedPin = Pins.GPIO25;
    private static GpioPin? led;

    public static int Main(int iteration)
    {
        if (led == null)
        {
            var gpio = new GpioController();
            led = gpio.OpenPin(LedPin, PinMode.Output);
        }
        bool on = (iteration & 1) == 0;
        led.Write(on);
        DelayHelper.DelayMicroseconds(500_000, true);
        int actual = (int)led.Read();
        return actual == (on ? 1 : 0) ? actual : -1;
    }
}
