# GPIO blink

`Program.cs` is an Olimex RP2350-PICO2-XL engineering entry, called repeatedly
with an iteration number. Its LED is `Pins.GPIO25`; this is not a universal
LED constant and is not the NUCLEO LED.

For a wizard-created NUCLEO-G491RE project, put this body in `Main`:

```csharp
using var gpio = new System.Device.Gpio.GpioController();
using var led = gpio.OpenPin(Pins.PA5, System.Device.Gpio.PinMode.Output);
while (true)
{
    led.Write(System.Device.Gpio.PinValue.High);
    System.Threading.Thread.Sleep(250);
    led.Write(System.Device.Gpio.PinValue.Low);
    System.Threading.Thread.Sleep(250);
}
```

PA5 drives onboard LD2; no external wire is needed.
GPIO ownership lasts until disposal. Avoid wiring an output directly to power
or ground.
