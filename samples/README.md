# Examples

Start with a project created by **NilFramework: New Project**. That gives the
application a locked board profile, the matching `Pins` vocabulary and SDK
references. These folders also contain engineering fixtures; they are not all
standalone applications that can be copied unchanged onto any board.

| Goal | Example | What it demonstrates |
| --- | --- | --- |
| First LED | [GpioBlink](GpioBlink/README.md) | Chip pin names, GPIO ownership and disposal |
| Serial loopback | [UartLoopback](UartLoopback/README.md) | `SerialPort`, bounded reads and writes |
| SPI DMA | [SpiDmaLoopback](SpiDmaLoopback/README.md) | Pending transfer, polling, data verification |
| Concurrent SPI/I2C | [AsyncTasks](AsyncTasks/README.md) | `await`, `WhenAny`, `WhenAll`, scheduler lifetime |
| Native callback | [NativeCallbacks](NativeCallbacks/README.md) | C# → C → C#, GC rooting, disposal and exceptions |

For physical wiring use the selected board's pinout viewer, with component
side and connector orientation checked. Chip names such as `Pins.PA9` are
electrical signals, not connector positions. Do not copy a route from a
different board. Set up wiring with power disconnected.

CPU-model success proves the managed/native contract against the test SDK
model. It does not prove a cable, real DMA timing or an attached sensor.
See [hardware coverage](../docs/reference/hardware-coverage.md) for existing results.

For USB-only NUCLEO runtime reliability checks, use the engineering
[CoreEndurance](CoreEndurance/README.md) workload. It requires no loopback
wires or sensor and does not replace peripheral qualification.
