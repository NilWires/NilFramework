# Coming from .NET nanoFramework

NilFramework follows the nanoFramework API for peripherals and drivers, so
most device code reads the same. The way a program is built, started and
scheduled is different. This page lists what to expect when you bring a
nanoFramework program over, and the steps that worked for the samples of the
nanoFramework Samples repository.

## What stays the same

- The namespaces and classes of the device API: `System.Device.Gpio`,
  `System.Device.Spi`, `System.Device.I2c`, `System.Device.Pwm`,
  `System.Device.Adc`, `System.IO.Ports`, and on ESP32
  `nanoFramework.Hardware.Esp32.Configuration.SetPinFunction`.
- `Debug.WriteLine` and `Console.WriteLine`, timers, events, `async`/`await`.
- With the graphics option: `nanoFramework.UI.DisplayControl`, `Bitmap`,
  `Font`, and the presentation layer (`Application`, `Window`, controls).
- A `Resource.resx` with its generated `Resource.Designer.cs`.

## What is different

| nanoFramework | NilFramework |
| --- | --- |
| A firmware image with the CLR is flashed once; programs are deployed to it as `.pe` files | Every build is a complete firmware image: your program, the runtime and the vendor SDK, compiled to native code |
| NuGet packages add libraries | The libraries are sources of the SDK, switched on by project properties (below). A NuGet package built for nanoFramework cannot be used |
| Threads (`new Thread`) | None. One managed context runs `Main`, event handlers, timers and `Task` continuations in turn |
| `Thread.Sleep(n)` lets other threads run | A finite sleep blocks everything: no handler or timer runs during it. Use a timer, `await Task.Delay(n)`, or a `WaitHandle.WaitOne(n)` |
| `Thread.Sleep(Timeout.Infinite)` at the end of `Main` | Works in a project with `NilFrameworkParkOnInfiniteSleep` (new projects have it): handlers and timers keep running |
| Any pin number the chip has | The pins the board profile lists; another pin fails with `ArgumentException`. See [board pinouts](board-pinout.md) |
| The display driver is part of the firmware | Named in the project: `NilFrameworkDisplayDriver` |
| Reflection, `Type.GetMethods`, attributes at run time | Not available, apart from a small part of `System.Type` and enum metadata |
| Unsupported code fails when it runs | Unsupported code fails the build, with the name of the method |

## Project properties you are likely to need

These properties, in the `PropertyGroup` of the `.csproj`, add what a
nanoFramework program usually takes for granted. A new project already has
the first two; only what a program uses reaches the firmware, so they cost
nothing there. A project made by hand, or by a version of the tool before
27 November 2026, needs them added:

| Property | Adds |
| --- | --- |
| `<NilFrameworkCollections>true</NilFrameworkCollections>` | `List<T>`, `Dictionary<,>`, `ArrayList`, `Hashtable`, `Queue`, `Stack`, string formatting and parsing, LINQ-style helpers |
| `<NilFrameworkTasks>true</NilFrameworkTasks>` | `Task`, `async`/`await`, `CancellationToken` |
| `<NilFrameworkHeapBytes>65536</NilFrameworkHeapBytes>` | A larger managed heap; a new project has 16 KiB (8 KiB on STM32) |
| `<NilFrameworkMaxMethods>1024</NilFrameworkMaxMethods>` | Room for a larger program; the default limit is 256 compiled methods |
| `<NilFrameworkGraphics>true</NilFrameworkGraphics>` and `<NilFrameworkDisplayDriver>Ili9341</NilFrameworkDisplayDriver>` | [Displays](device-apis.md#displays-experimental), bitmaps, fonts, images |
| `<NilFrameworkPresentation>true</NilFrameworkPresentation>` | The presentation layer, on top of graphics |
| `<NilFrameworkNetwork>true</NilFrameworkNetwork>` | [Networking](projects-and-builds.md#networking-experimental-esp32-c6-only) on ESP32-C6 |

Resources are named as an item:

```xml
<ItemGroup>
  <NilFrameworkResource Include="Resource.resx" Designer="Resource.Designer.cs" />
</ItemGroup>
```

The build replaces the generated designer with code that holds the data.
Strings, byte arrays, `.tinyfnt` fonts and JPEG, GIF and .bmp images are
accepted; a PNG or an icon is refused.

## Bringing a program over

1. Create a project for your board with **NilFramework: New Project**.
2. Copy the `.cs` files of the program into it, without `Properties/AssemblyInfo.cs`
   and without `Resource.Designer.cs` if you name the resources as above.
3. Set `NilFrameworkEntryPoint` to the full name of the entry method, for
   example `Blinky.Program.Main`.
4. Change the pin numbers to pins of your board. The samples say where.
5. Add the properties above that the program needs and build. Read the
   first error: it names the method and what is missing.
6. If a handler must run while `Main` waits, replace the finite
   `Thread.Sleep` in `Main` as in the table.

## Known gaps you may meet first

- **Libraries that are not there:** nanoFramework.Json, logging
  (`Microsoft.Extensions.Logging`), the `Iot.Device` bindings, the web
  server, Bluetooth and the Azure client.
- **Programs that create threads** have to be restructured around timers,
  events or `async`/`await`.
- **Touch input** for the presentation layer.

## What has been tried

All 147 projects of the nanoFramework Samples repository were compiled
unchanged on 25 November 2026: 41 compiled, and of those 36 produced
firmware for the ESP32-C6. Six ran as written; most of the others stopped
at the first pin that belongs to another board, and ran after the pin
numbers were changed where that was tried.

The Graphics/Primitives and Graphics/SimpleWpf samples have run on an
ESP32-C6 with an ILI9341 display with only their pin numbers changed.

A comparison of speed on the same board is described with
[the benchmark](../../tests/benchmarks/nanoframework-comparison/README.md).
