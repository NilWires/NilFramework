# Boards: cable, first load and console

What to plug in for each board that has run NilFramework firmware, how the
first image gets into it, and where `Console.WriteLine` appears. The commands
are those of [the device tool](debugging.md#the-device-tool); the VS Code
extension runs the same steps behind **Load Project**, **Debug Project** and
**Device Logs**.

What has been observed on each board is listed under
[hardware coverage](../reference/hardware-coverage.md). A board that is not on
this page is built and run on the CPU model only.

## Offered by the new-project wizard

### ST NUCLEO-G491RE

- **Cable.** One USB cable to the ST-LINK connector of the board. It carries
  loading, debugging and a serial port.
- **First load.** Nothing to prepare: the on-board ST-LINK loads the image
  (`stlink-swd`). Install the ST-LINK driver of the vendor first.
- **Console.** The serial port of the ST-LINK, 115200 8N1. With Debug
  firmware and the debug agent, the agent's port.
- **Debugging.** Over the ST-LINK, or over the same serial port with the
  NilFramework agent ([details](debugging.md#stm32-over-one-serial-port)).
- **Pins.** [Board pinouts](board-pinout.md#nucleo-g491re) shows the
  connectors and the pins the profile reserves.

### Raspberry Pi Pico 2 and Olimex RP2350-PICO2-XL

- **Cable.** One USB cable to the board.
- **First load.** Hold BOOTSEL while plugging the cable in; the board appears
  as a drive and the image is copied to it (`uf2`). After that, Debug
  firmware is reloaded without the button: the tool asks the running
  firmware to restart into the loader (`usb-agent`). Release firmware has no
  agent, so the next load after one needs BOOTSEL again.
- **Console.** The USB serial port, in a project with USB debugging or
  `NilFrameworkUsbDiagnostics`. Text written while no program has the port
  open is lost, so the first lines after a reset are usually missed.
- **Debugging.** Over the same USB cable, Debug builds only
  ([limits](debugging.md#usb-agent-limits)).
- **A caution.** A debug probe built on an RP2350 looks like a board in the
  device list. The tool restarts a device only after it has said that it
  runs NilFramework firmware of the project's board; still, check the serial
  number you select.

### Espressif ESP32-C6-DevKitC-1 (experimental)

The board has two USB connectors.

- **"USB" connector** (the chip's own USB): loading (`esp-usb-jtag`), the
  console of the application and debugging. Use this one.
- **"UART" connector** (a USB-UART bridge): loading through the ROM loader
  (`esp-rom-uart`) works. The boot messages of the chip appear there, the
  output of the application does not.
- **Console.** `Console.WriteLine` on the "USB" connector. When the entry
  method returns or fails, the firmware prints
  `NilFramework C6 application result=<n> exception=<kind>` and repeats it
  every five seconds, so a terminal opened late still shows how the program
  ended.
- **Pins.** A program may open the pins the profile lists; version 1.1.0 of
  the profile allows fourteen. Opening another pin fails with an
  `ArgumentException`.
- **Experimental:** [networking](projects-and-builds.md#networking-experimental-esp32-c6-only)
  and [displays](device-apis.md#displays-experimental).

## In the catalog, not offered by the wizard

These boards have run firmware, from projects created on the command line
with `nilframework-device create --board <id>`. The steps from a new project
to a running board have not been walked for them in the installed extension.

### SparkFun Thing Plus STM32F405 and an STM32H743 development board

- **Cable.** One USB cable to the chip's own USB port; no probe.
- **First load.** Hold BOOT, press RESET; the chip's loader appears as a
  `usb-dfu` device. Windows needs the WinUSB driver for it once
  ([details](debugging.md#stm32-over-the-chips-own-usb-port)).
- **After that.** Debug firmware answers on the same port as a serial port
  and is reloaded and debugged through it. Release firmware needs BOOT again.
- **Console.** The agent's port with Debug firmware. The console of firmware
  without the agent has not been run on these boards.

## When several devices are connected

The tool never picks one silently. `detect` lists what it sees; name the
device with `--serial`, and with `--connection` when one device offers two
ways. In VS Code the same choice is a list.
