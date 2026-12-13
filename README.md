# NilFramework

C# for microcontrollers, compiled ahead of time to native code.

NilFramework takes a C# application, compiles it through LLVM together with a
small managed runtime, and links it with the SDK of the chip vendor into
ordinary firmware. There is no interpreter and no runtime loader on the
device. It is developed as the foundation for NilWires.

```csharp
using System.Device.Gpio;
using System.Threading;

public static class Program
{
    public static void Main()
    {
        GpioPin led = new GpioController().OpenPin(25, PinMode.Output);
        while (true)
        {
            led.Toggle();
            Thread.Sleep(500);
        }
    }
}
```

## What it gives you

- **Native speed.** The same C# benchmark on one ESP32-C6 ran from 2.5 to
  over 200 times faster than under the .NET nanoFramework interpreter, most
  tests between 9 and 80 times
  ([the benchmark and its results](tests/benchmarks/nanoframework-comparison/README.md)).
- **Familiar device APIs.** GPIO, SPI, I2C, UART, ADC and PWM follow the
  .NET nanoFramework API, so existing drivers are easy to bring over.
- **Managed code where it helps.** Objects, a garbage collector, exceptions,
  generics, collections, strings, `async`/`await`, timers and events.
- **C and C++ next to C#.** `DllImport` calls a C function that is linked
  into the same firmware, and native code can call back into managed code
  ([native interop](docs/guides/native-interop.md)).
- **Source debugging** of C# from VS Code: breakpoints, stepping, locals and
  object fields ([debugging](docs/guides/debugging.md)).
- **A CPU model on the PC.** A project can be built and run without a board.

The execution model is NilFramework's own: one managed context with events
and `Task`/`await`. There are no managed threads, no reflection over
arbitrary types and no loading of assemblies at run time; code that needs
them does not build. See
[language and runtime](docs/reference/language-and-runtime.md) and
[libraries and compatibility](docs/guides/libraries-and-compatibility.md).

## Status

This is a proof of concept: it shows that the approach works on real boards
and is not ready for products. Interfaces, the project format and the
runtime ABI can change without notice. It is developed and tested on
Windows x64 with VS Code.

| Board | What has run on the board |
| --- | --- |
| ST NUCLEO-G491RE | C#, garbage collection, GPIO and interrupts, UART, SPI and I2C with DMA, ADC, PWM, console, debugging over ST-LINK |
| Raspberry Pi Pico 2 | Loading over USB, console, USB debugging from VS Code |
| Olimex RP2350-PICO2-XL | GPIO and interrupts, SPI with DMA, UART, USB debugging |
| Espressif ESP32-C6-DevKitC-1 | Console, an ILI9341 display with bitmaps, fonts and the nanoFramework presentation layer; experimental Wi-Fi, TCP, TLS, HTTP and MQTT |

These four are offered by the new-project wizard; the ESP32-C6 is the
newest of them and experimental. Each row names what was observed on that
board, not everything the board can do; the other
boards of the catalog are built and run on the CPU model only. Details,
dates and limits are in [status](docs/reference/status.md),
[hardware coverage](docs/reference/hardware-coverage.md) and
[validation levels](docs/reference/validation.md).

## Start

1. [Getting started](docs/guides/getting-started.md): install, create a
   project, build it, run it on the model or load it into a board.
   [Boards](docs/guides/boards.md) tells what to plug in.
2. [Projects and builds](docs/guides/projects-and-builds.md) and
   [device APIs](docs/guides/device-apis.md).
3. [Coming from .NET nanoFramework](docs/guides/from-nanoframework.md)
   if you bring an existing program.

The whole manual starts at [docs/README.md](docs/README.md).

## How it was made

Nearly all of the code, tests and documentation were written by AI coding
agents (Claude and Codex) under the direction of the author, who set the
goals, made the design decisions and checked the results on the boards.
Read the code with that in mind, and open an issue where it shows.

## License

NilFramework is released under the [MIT license](LICENSE).

Peripheral and library APIs follow [.NET nanoFramework](https://github.com/nanoframework),
and some source files are taken or adapted from nanoFramework and from the
.NET runtime (both MIT, copyright .NET Foundation and Contributors). Those
files keep their headers; the licence text, the source repository and the
commit of each are in the `THIRD-PARTY-NOTICES.txt` files of
[the framework](framework/THIRD-PARTY-NOTICES.txt),
[the compiler](compiler/NilFramework.Compiler/THIRD-PARTY-NOTICES.txt) and
[the reference profile tool](tooling/NilFramework.ReferenceProfile/THIRD-PARTY-NOTICES.txt).
NilFramework is not part of the nanoFramework project and is not binary
compatible with its runtime.

Some builds download further sources at pinned commits instead of keeping
them here: BearSSL (MIT) for the TLS client and the nanoFramework
System.Net.Http client (MIT). Firmware is linked with the SDK of the chip
vendor, which keeps its own licence.

See [SECURITY.md](SECURITY.md) for reporting a vulnerability and
[CONTRIBUTING.md](CONTRIBUTING.md) for changes.
