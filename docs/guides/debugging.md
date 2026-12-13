# Debugging

Use a Debug build and keep its ELF and bound `.nilframework.json` sidecar together.
The sidecar records source/type information and the ELF hash. Renaming an old
map cannot make it describe a new image. Host debug metadata is not a general
reflection runtime in firmware.

## VS Code workflow

Run **NilFramework: Debug Project**. The extension builds Debug firmware, selects
the device, loads the matching image and starts the appropriate transport/DAP
session. Place breakpoints in executable C# statements. Use stepping, locals,
object fields and supported read-only watches. A field expression such as
`cell.Value` reads metadata-described storage; it does not run a property getter.

Optimized methods/locals may be inlined or unavailable. The adapter is not a
complete C# expression evaluator: arbitrary managed calls from Watch are not
supported. A verified breakpoint location alone does not prove that hardware
execution has reached it.

## Connections

| Connection | Requirements and scope |
| --- | --- |
| ST-LINK / SWD | Compatible MCU, probe driver, OpenOCD and matching GDB; an onboard probe needs no separate external adapter |
| J-Link / SWD | Vendor SEGGER installation and compatible target; Nordic DKs provide an onboard probe |
| ESP USB-JTAG | Supported chip/USB interface, ESP-IDF OpenOCD and RISC-V GDB |
| RP2350 USB agent | Matching instrumented Debug firmware and USB serial access; no SWD probe required |
| STM32 serial agent | NUCLEO-G491RE: matching instrumented Debug firmware and one serial port (the board console UART); no SWD probe required |

UF2/ROM upload is a loading mechanism, not itself a source debugger. Likewise,
a USB-UART bridge does not automatically provide SWD/JTAG capabilities.

An explicit ST-LINK load can retry a failed connection under reset when the
running firmware prevents normal access. It rechecks MCU identity before writing.
Passive discovery and identification do not use this reset fallback.

## The device tool

Everything that touches a connected board is done by one program,
`nilframework-device`: listing devices, checking a board, loading, the debug
plan, console output and the bootloader install. The VS Code extension calls
it for you. From a terminal, in an installed SDK:

```text
dotnet <sdk>/tools/device-tool/nilframework-device.dll detect --project <project folder>
```

In a source checkout, from a folder inside it, use
`dotnet run --project tooling/NilFramework.Device --artifacts-path <folder outside the checkout> --`
instead; build output inside the checkout would make existing builds stale.
The commands below are written as `nilframework-device ...`.

- Every command prints one JSON object.
- `detect` is passive. `flash`, `debug-plan`, `install-bootloader` and `logs`
  only print a plan until `--execute` is given.
- When several devices match, name one with `--serial` (and `--connection`
  when one device offers two kinds). A serial port, a USB-UART bridge and a
  J-Link are never chosen silently.
- An RP2350 that runs firmware is restarted into its ROM loader only after it
  says that it runs NilFramework Debug firmware for the project's board. A
  debug probe built on the same chip looks the same in the device list.

The same program creates and builds projects
(see [projects and builds](projects-and-builds.md)).

## STM32 over one serial port

A NUCLEO-G491RE Debug build answers an identity query on its console UART
(115200 8N1). The device list offers every USB serial port as `serial`; the
board is asked who it is only when you load or debug, and a different board is
refused before anything is erased. Two loaders exist:

- **Chip loader** (default). The firmware restarts into the STM32 system-memory
  loader. A blank or unresponsive board needs that loader started by hand
  (BOOT0) and `flash --port COMn --bootloader-ready`.
- **NilFramework bootloader** (opt-in). Install it once with
  `nilframework-device install-bootloader --board nucleo-g491re --port COMn --execute`,
  then set `<NilFrameworkBootloader>true</NilFrameworkBootloader>` in the
  project. A build made for the bootloader is loaded over the serial port
  only; an ST-LINK is refused, because the bootloader starts nothing it did
  not record itself. The application is linked 16 KiB into Flash. The bootloader checks
  the whole image itself before recording it, never starts an unrecorded or
  damaged image, and stays active when the user button is held through reset.
  It does not replace itself.

Release firmware has no agent: it cannot be identified or asked to restart.
With the NilFramework bootloader, hold the button through a reset and load.

## STM32 over the chip's own USB port

A board with no probe and no USB-UART bridge is loaded through the system
loader that its BOOT button starts. Hold BOOT, press RESET (or plug the cable
in); `detect` then lists a `usb-dfu` device.

```text
nilframework-device flash --report <device-build.json> --connection usb-dfu --execute
```

- Windows needs the WinUSB driver for the device `STM32 BOOTLOADER`
  (`0483:df11`). Install it once per computer, for example with Zadig; it then
  applies to every board in this mode. No USB library is required.
- The loader reports no chip type. The only check before erasing is that the
  Flash layout it declares has the size of the project's board profile.
- Only the sectors the image touches are erased; the image is read back and
  started. The loader itself offers loading only.

The BOOT button is needed for the first load only. Debug firmware of a
supported board then answers on the same USB port as an ordinary serial port
(no driver to install on Windows 10 or later), listed by `detect` as a
`serial` device with the same serial number:

```text
nilframework-device flash --report <device-build.json> --connection serial --serial <number> --execute
nilframework-device debug-plan --report <device-build.json> --connection serial --serial <number>
```

`flash` asks the firmware who it is, refuses another board, restarts it into
the chip loader, loads, and checks that the new build reports itself.
Debugging works as over a UART. Release firmware has no agent: after loading
one, the next load needs the BOOT button again.

Supported boards: SparkFun Thing Plus STM32F405 and `stm32h743-dev` (an
STM32H743VI development board). An F4 board
needs its crystal frequency for USB and is added explicitly; H7 uses the
internal 48 MHz oscillator. The H743 loader reports the same serial number on
every board, so keep only one board in loader mode while loading.

## USB-agent limits

RP2350 USB debugging uses cooperative instrumented safe points. The agent exists
only in Debug builds. Native C debugging requires explicit supported statement
instrumentation; arbitrary uninstrumented third-party C code is not automatically
debuggable through this agent. Native SWD/JTAG and cooperative USB debugging have
different stopping guarantees, especially inside blocking code and IRQs.

The host verifies running-image identity and matching Flash ranges before USB
debugging. If identity differs, load the matching Debug image first. Disconnect
cleanly so the agent can release the paused managed execution path.

## Restart and logs

SWD/JTAG sessions with a supported reset strategy provide DAP Restart while
preserving source breakpoints. A restart resets target execution; it does not
mean every external device has been reset. The extension owns only the debug
server it started and leaves unrelated sessions alone.

Use **NilFramework: Device Logs** for serial diagnostics. Port numbers are
machine-specific. A one-shot startup message may occur before a log reader opens;
capture before resetting if that message is needed for diagnosis.

`Console.WriteLine` and `Debug.WriteLine` of the application (`Debug` in
Debug builds only) appear on the board's serial console:

| Board | Console |
| --- | --- |
| ESP32-C6 | The USB serial port. |
| STM32, Debug firmware with the debug agent | The agent's port, also while a debugger is attached. |
| Nucleo boards with a G0 or G4 chip, firmware without the agent | The serial port of the on-board ST-LINK, 115200 8N1. A write waits for the UART, about 87 us a character. |
| RP2350 with `NilFrameworkUsbDiagnostics` or USB debugging | The USB serial port. Text written while no program has the port open is lost. |

When the entry method of an ESP32-C6 application returns or fails, the
firmware prints `NilFramework C6 application result=<n> exception=<kind>` and
repeats the line every five seconds with `(ended)`, so that a host that opens
the port later still sees how the program ended.

On any other board, and on an RP2350 project without the USB port, the text
is kept in the `NilFramework.Diagnostics.DebugLog` buffer of 512 characters
and is not sent anywhere by itself. The consoles have run on a board for
the ESP32-C6, the RP2350 (a Raspberry Pi Pico 2) and the STM32G4 (a
NUCLEO-G491RE, both through the ST-LINK port and through the debug agent).
The other STM32 families have the console built into the firmware and have
not been run with it on a board.
