# Physical GPIO names

Import `NilFramework.Hardware` to use `Pins`. The build selects one platform's
class; the constants are also exported by platform framework/reference assemblies.

```csharp
using System.Device.Gpio;
using NilFramework.Hardware;

public static class Program
{
    private const int LedPin = Pins.PA5; // STM32 application wiring.
    public static int Main()
    {
        using var gpio = new GpioController();
        using var led = gpio.OpenPin(LedPin, PinMode.Output);
        led.Write(PinValue.High);
        return 0;
    }
}
```

| Build platform | Example | Native integer encoding |
| --- | --- | --- |
| STM32 | `Pins.PA5`, `Pins.PB8`, `Pins.PC13` | Port index * 16 + bit: 5, 24, 45 |
| RP2350 / RP2354 | `Pins.GPIO25` | GPIO index: 25 |
| ESP32 | `Pins.GPIO8` | GPIO index: 8 |
| nRF54L15 | `Pins.P2_09` | Port index * 32 + bit: 73 |

Use a constant wherever the existing nanoFramework-compatible API accepts an
integer pin number, for example `gpio.OpenPin(Pins.PA5, PinMode.Output)` or
`new SpiConnectionSettings(1, Pins.PA4)`. Bus IDs, ADC channel IDs and PWM chip
IDs are not GPIO numbers and must not be replaced by pin constants.

There are no generated `BoardPins`, `AppPins`, `Pins.Led`, D13 or A2 aliases.
Names such as D13, A2 and CN7-32 remain in the [board pinout viewer](board-pinout.md).
Application code may declare its own ordinary constants to describe wiring.
Reusable drivers should accept integer pin parameters: a constant is inlined
into its consuming assembly and must not hard-code one board into a shared driver.

## Scope and safety

The public fields are `const int`, with no static initializer, lookup table or
pin-opening side effect. Named and numeric constant use produce identical IL
in the checked probes. This adds no runtime ABI entry point or GPIO fast-path work.
Metadata/reference assemblies contain the names; this is not a claim that every
linked image is byte-for-byte identical under all reflection/linker settings.

STM32 names cover PA0-PK15 as a family namespace. RP names cover GPIO0-GPIO47,
including B-package pads absent from A-package boards. The presence of a name
does not promise that the selected chip package bonds it or the board exposes it.
Backend allowed masks, reservations, mode support and ownership checks remain
authoritative. A named reserved/unavailable pin must still fail to open.

ESP32-C3 builds expose GPIO0-GPIO21; ESP32-C6 builds expose GPIO0-GPIO30 through
`NilFrameworkEspTarget`. Some pads are used for flash or unavailable on a board.
This does not add support for other ESP32 chips to the existing backend.

nRF54L15 names cover P0.00-P0.06, P1.00-P1.16 and P2.00-P2.10 according to the
GPIO port ranges in the pinned Nordic SDK headers. Board allowlists and SDK
device masks continue to restrict usable pads. Other Nordic chips need their
own supported port catalog rather than reusing these ranges blindly.

## Generation and examples

`tooling/generate-pins.py --write` produces the four checked-in platform files.
Running it without `--write` verifies deterministic generated output.
The selected framework props include only the matching platform file.

The [PinNames sample](../../samples/PinNames/Program.cs) demonstrates physical
names, GPIO writes/readback, GC and a rejected unavailable pin on CPU test doubles.
It is not a wiring-free hardware test. GpioBlink, GpioIrqLoopback,
NucleoG491Hardware, Nrf54Peripherals and generated PeripheralFixture sources also
use the physical names. Pin naming does not change peripheral initialization,
route selection, ownership or disposal behavior.
