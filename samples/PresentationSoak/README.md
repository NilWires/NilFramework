# Presentation soak on ESP32-C6

This qualification application runs the five demos of nanoFramework's
Graphics/SimpleWpf sample: vertical and horizontal stack panels, canvas,
scrolling text and free drawing. Sample code and resources originate from
[nanoFramework/Samples](https://github.com/nanoframework/Samples), snapshot
`3348831`; their original copyright notices are retained.

The adaptations replace physical GPIO buttons with automated routed button
events, add the Harness.Start call before Application.Run, and configure the
display wiring. No extra button wiring is needed. This does not qualify GPIO
input hardware. The footer uses NinaB, which includes '/' and '-'; the smaller
Segoe resource used by the earlier hardware probe omitted those characters.

The harness opens, repaints and closes all five demos, scrolls the text viewer
and animates menu selection. It runs 30 cycles (150 demo openings), nominally
ten minutes. Every cycle forces GC and prints managed payload, objects,
handles, pending continuations, free space, ESP-IDF free heap and main-task
stack high-water mark. After two warm-up cycles, logical live bytes, object and
handle counts and pending continuations must remain constant. Allocator capacity
may vary because its payload figure includes unsplittable block tails. The
logical-size diagnostic is enabled only in qualification builds; ordinary
firmware and the runtime ABI are unchanged. A UI exception
or resource-count change fails the run. The final PASS leaves the menu visible.

The ESP-IDF stack high-water mark is remaining stack space in bytes on this
target. ESP-IDF heap figures are observations; exact equality is not asserted.
Rendering counts show callback execution, not physical pixel readback. A person
must confirm the display separately.

Wiring: SCK GPIO6, MOSI GPIO7, CS GPIO10, D/C GPIO2, RESET GPIO3,
backlight GPIO11, VCC 3V3 and common GND. MISO is not connected.

Build with the device CLI and an explicit external output directory:

```text
nilframework-device build --project samples/PresentationSoak --output <external-build> --configuration Release --tools <tools.json>
```

Flash only after verifying the target identity. Capture USB serial output for
at least eleven minutes and require `PRESENTATION PASS cycles=30 windows=150`.
Any `PRESENTATION FAIL`, unhandled exception or native panic invalidates the run.
