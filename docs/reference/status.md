# Status and known limits

NilFramework is a proof of concept under active development. It has an executable AOT compiler,
portable managed runtime, selected framework APIs, native interop, platform
adapters and a VS Code/DAP workflow. It is not yet a general replacement for
desktop .NET or every nanoFramework/TinyCLR application.

## Current focus

The primary scope is the core framework, peripheral correctness and usable
development tools. nanoFramework API compatibility for peripherals and drivers has priority; the
execution model is single-context by design (see [architecture](architecture.md)). Network/radio work
is experimental. On an ESP32-C6 board a project that opts in can join a Wi-Fi
network from C# and exchange data over TCP as a client and as a server. Timers and
events keep running while a socket call or the Wi-Fi connect waits. A TLS 1.2 client connection has run on that
board as well, with the clock set by the SNTP client, and HTTP and HTTPS requests with the nanoFramework
HTTP client and MQTT 3.1.1 sessions with the
framework's own client.
The other platforms have no network provider. None of this is a claim of production network readiness. The TinyCLR facade remains incomplete.

Graphics are experimental as well. A project that opts in gets the display,
bitmap, font and image API of nanoFramework in managed code over SPI, and the
nanoFramework presentation layer (windows, controls, a dispatcher, button
input) from its sources. One ILI9341 module on an ESP32-C6 has shown them
(first picture,
presentation soak); the other
display controllers and boards have run on the CPU model only, and there is
no touch input. See [displays](../guides/device-apis.md#displays-experimental).

## Boards a new project can use

The new-project wizard offers the boards that the catalog marks as
selectable: NUCLEO-G491RE, Raspberry Pi Pico 2, Olimex RP2350-PICO2-XL and,
as an experimental target, ESP32-C6-DevKitC-1. The catalog holds further
profiles (other STM32 boards, the nRF54L15 DK), and `nilframework-device
create --board <id>` makes a project for any of them; they are not offered
because the path from a new project to a running board has not been walked
for them in the installed extension. [Boards](../guides/boards.md) tells what to plug
in and how the first image is loaded. What ran on each board is listed under
[hardware coverage](hardware-coverage.md).

## Hardware support

Board profiles, CPU-model execution, real-SDK linking and physical peripheral
tests are separate qualifications. The board catalog describes selectable
configurations; it is not a list of fully certified products. A new profile may
reuse an existing chip backend, but cannot supply a missing backend by itself.

Physical acceptance has been recorded for selected Olimex RP2350 functions and
the G491RE C#/GC/ST-LINK debugging workflow. Selected G491RE GPIO/IRQ, UART and
SPI/DMA cancellation/recovery, ADC/PWM endpoints and I2C sensor reads also have physical evidence.
Those results do not establish all
peripherals, all boards sharing the chip family, long-term endurance or every
debug transport. Use recorded evidence for the specific feature being deployed.

A 15-minute G491RE/GY-273 soak
also exercised repeated I2C/DMA/Task operations and stress GC with stable
post-collection memory and zero retained handles/continuations. I2C NACK, active-DMA cancellation and timeout recovery
have also passed on this G491/GY-273 setup. Broader electrical fault injection
and stack/GC-pause measurements remain separate work.

The ADS1015-like module also passed a grounded-input smoke test after a wiring
repair and physical conversion-ready event checks,
including GC, unsubscribe/resubscribe, disposal and pin reuse. This does not
establish calibrated ADC accuracy or ADS1015/ADS1115 data-rate API equivalence.

## Remaining product work

The [peripheral release gates](peripheral-readiness.md) separate completed
software checks, existing physical evidence and remaining board acceptance.

- Per-board physical validation of peripheral backends, failure handling and timing.
- Broader real-library compatibility beyond the selected bounded API surface.
- Debugger usability and coverage, especially optimized and arbitrary native code.
- Packaging/distribution, supported-host coverage and installation hardening.
- Workload-specific Flash/RAM/stack budgets, GC pauses and long-duration reliability.

Unsupported behavior must be explicit. A successful compile, API count or large
number of Samples is not the definition of system completion. See
[validation levels](validation.md) for how to interpret results.
