# Device APIs

Application code uses nanoFramework-compatible namespaces rather than generated
application-specific classes such as `Board.Spi.Display`. Board configuration
describes routes and capabilities; the application chooses pins, buses and settings.

| Area | Managed API family |
| --- | --- |
| GPIO | `System.Device.Gpio` |
| SPI | `System.Device.Spi` |
| I2C | `System.Device.I2c` |
| ADC | `System.Device.Adc` |
| PWM | `System.Device.Pwm` |
| UART | `System.IO.Ports` |

Exact overloads and platform capabilities are bounded by the selected profile.
Source compatibility is evaluated against pinned upstream versions, not every
version of those namespaces on desktop .NET or another firmware.

## Ownership

Dispose devices and operations deterministically. Pins, chip selects and buses
share native ownership checks; opening two incompatible users is not resolved by
silently reconfiguring the hardware. Do not assume that disposing a GPIO output
leaves its last output level driven.

Generated board routes are not a wiring detector. Validate the selected chip
package, external connections and voltage levels before loading a peripheral
application. CPU-only starters deliberately avoid application GPIO activity.

## Events and asynchronous operations

GPIO events and debounce use bounded native capture/delivery paths. Managed
handlers execute in the managed owner context rather than directly inside an ISR.
Debounce semantics must be evaluated against captured event timing, not delayed
handler arrival alone.

A subscription to one edge reports that edge for every hardware trigger, even
when the pulse ended before the interrupt handler sampled the pin. A both-edge
subscription has to classify by the sampled level on the STM32, ESP32 and nRF54
backends: a pulse shorter than the handler latency is then reported as its
trailing edge, and two edges inside that latency can merge into one event.
Subscribe to a single edge when short pulses matter.

NilFramework's Begin/Poll and Task-based extensions are separate from the
nanoFramework compatibility contract. A cooperative scheduler advances managed
work; it does not turn blocking native calls into concurrent managed execution.
Completion, cancellation and timeout are distinct terminal outcomes. Dispose
operations after they finish or cancellation is confirmed to release retained
buffers/handles. Cancellation and timeout request backend shutdown; Task-based
operations keep their buffers and bus until the backend reports a terminal state.
A timeout is not a guarantee of immediate hardware shutdown. The scheduler keeps
polling while cancellation is pending; normal continuations run after resource
release. If a poll/cancellation/release failure prevents confirmed shutdown, the
Task faults once and native handles keep the buffers pinned. This quarantines the
operation/bus until backend recovery or reset; unrelated scheduler work continues.
A failed Task is not proof that quarantined buffers are available for reuse.

An asynchronous I2C bus timeout completes with the transfer status
`ClockStretchTimeout` on every backend; SPI has no status channel and reports a
timeout error. A transfer that the hardware finished before its deadline is a
completed transfer even if the application polls later. On STM32, an I2C bus
that cannot be restored after a cancelled or timed-out DMA transfer ends that
operation and rejects further transfers until the last device on the bus is
disposed and reopened; reopening repeats the bus recovery.

An `await` never fails for lack of continuation capacity: each async method owns
its continuation. The 64-entry limit applies only to explicit
`OnCompleted`/`Scheduler.Post` registrations, which fail at the call site.

DMA is backend-specific. An asynchronous operation may use hardware DMA,
interrupt-driven work or a native worker. In particular, asynchronous I2C does
not universally imply DMA support. Refer to the target's implementation and
validation evidence rather than inferring a transport from an API name.

## Displays (experimental)

`<NilFrameworkGraphics>true</NilFrameworkGraphics>` adds the first part of the
nanoFramework graphics API: `System.Drawing.Color`, `Point`, `Rectangle` and
`Size`, the graphic drivers of five SPI display controllers (ILI9341, ILI9342,
ST7735, ST7789, GC9A01), `nanoFramework.UI.DisplayControl`,
`nanoFramework.UI.Bitmap` and `nanoFramework.UI.Font`.

```csharp
var spi = new SpiConfiguration(1, chipSelect, dataCommand, reset, backLight);
var screen = new ScreenConfiguration(0, 0, 320, 240, Ili9341.GraphicDriver);
DisplayControl.Initialize(spi, screen);
DisplayControl.Clear();
DisplayControl.Fill(0, 0, 64, 240, Color.Red);
DisplayControl.Write(10, 10, 32, 32, pixels);   // ushort[]: red in the 5 high bits, green 6, blue 5
```

`DisplayControl` here is managed code over `SpiDevice` and `GpioPin`, so it
works on every board with SPI; in nanoFramework the same class calls C++ code
of the firmware. The bus number is the one of the board profile; a reset or
backlight pin of -1 is not used. `Fill` and `Close` are additions.

In nanoFramework the driver of the display is part of the firmware image, so
its samples give `ScreenConfiguration` no driver. For such code name the
driver in the project: `<NilFrameworkDisplayDriver>Ili9341</NilFrameworkDisplayDriver>`
(or `Ili9342`, `St7735`, `St7789`, `Gc9A01`). `DisplayControl.FullScreen` is
a bitmap of the whole screen, created at first use, if the buffer size given
to `Initialize` is at least two bytes a pixel; otherwise it is `null`.

```csharp
var image = new Bitmap(120, 80);                 // 2 bytes a pixel on the managed heap
image.FillRectangle(0, 0, 120, 80, Color.Navy);
image.DrawRectangle(4, 4, 112, 72, 2, Color.White);
image.DrawEllipse(Color.Yellow, 1, 60, 40, 30, 20, Color.Red, 30, 40, Color.Orange, 90, 40);
image.DrawLine(Color.White, 1, 0, 0, 119, 79);
image.Flush(0, 0, 120, 80, 100, 80);             // to the display at (100, 80)
```

`Bitmap` draws pixels, lines, rectangles with square or round corners,
ellipses, fills of one color, of a gradient and with opacity, text, and
other bitmaps: copied, stretched, tiled, rotated, scaled in nine slices,
with one color left out. Drawing is limited by `SetClippingRectangle`.
`new Bitmap(bytes, type)` decodes an image file in managed code:

| Type | What is decoded |
|---|---|
| `Bmp` | uncompressed Windows .bmp of 8, 16, 24 or 32 bits a pixel |
| `Jpeg` | baseline and extended sequential JPEG, gray or YCbCr, colour at full or half resolution; progressive files are refused |
| `Gif` | the first image of a GIF file, interlaced or not; transparent pixels become black, an animation is not played |

The decoded bitmap takes two bytes a pixel; the decoder itself needs a few
kilobytes more (about 17 KB for GIF) whatever the size of the image. A bitmap of the whole 320 x 240 screen
takes 153,600 bytes, so `NilFrameworkHeapBytes` must allow for it; smaller
bitmaps flushed to their place need less. Results agree with nanoFramework
in what is drawn, not pixel for pixel: a gradient changes along the line
between its two points, a stretched or rotated image takes the nearest
pixel, the outline of a round shape lies inside it, and a JPEG whose colour
is stored at half resolution is not smoothed along colour edges.

A font is a `.tinyfnt` file in the resources of the project, as in
nanoFramework. Keep the `.resx` file and the `Resource.Designer.cs` that
Visual Studio generated, and name them in the project; the build replaces
the designer with code that holds the data, so `Resource.GetFont`,
`GetString` and `GetBytes` work unchanged:

```xml
<NilFrameworkResource Include="Resource.resx" Designer="Resource.Designer.cs" />
```

```csharp
Font font = Resource.GetFont(Resource.FontResources.SegoeUIRegular12);
image.DrawText("Hello", font, Color.White, 10, 10);
image.DrawTextInRect(longText, 0, 40, 120, 40, (uint)DrawTextOptions.WordWrap, Color.White, font);
font.ComputeExtent("Hello", out int width, out int height);
```

`DrawTextInRect` wraps at words, aligns left, center or right, and stops at
the height of the rectangle; the ellipsis options are not applied. Fonts
with anti-aliasing data are drawn without it. `Resource.GetBitmap` works
for resources that are JPEG, GIF or .bmp files; a PNG or an icon is refused
at build time. Every call decodes the image again, so keep the bitmap.

`<NilFrameworkPresentation>true</NilFrameworkPresentation>` adds, on top of
`NilFrameworkGraphics`, the sources of the nanoFramework presentation layer
as they are: `Application`, `Window`, `WindowManager`, the controls (`Text`,
`TextFlow`, `Image`, `Border`, `Panel`, `StackPanel`, `Canvas`, `ListBox`,
`ScrollViewer`), shapes, brushes and pens, the dispatcher and its timer, and
button input through `InputManager`. All of it runs as the one managed
owner: `Application.Run` is the loop of the program, a method marked
synchronized is compiled as a plain method, and `Thread.ManagedThreadId` is
always 1. Events reach it only from managed code (`EventSink.PostManagedEvent`,
or a button provider built on `GpioPin` events, as in the SimpleWpf sample);
there is no touch panel driver, and `TouchPanel`, `TouchCollectorConfiguration`
and `Ink` cannot be used.

Not there yet: PNG images, I2C and monochrome displays and touch input. What is there runs on a CPU model that records the SPI bytes
and pin writes, and has drawn on one ILI9341 module from an ESP32-C6. The other drivers and boards have not driven a display.

`DisplayControl.MaximumClockFrequency` (an addition, 40 MHz unless set) limits the
SPI clock; set it lower before `Initialize` for long or loose wires.

## Choosing an example

Use an example whose pin assignments and external hardware match your profile.
The repository contains focused peripheral samples, but their historical wiring
and measurements are not portable board defaults. See [validation levels](../reference/validation.md)
for the distinction between model, SDK and physical-device coverage.
