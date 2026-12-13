# Combined peripheral qualification

Build preparation does not contact a board. Physical execution is a separate,
explicit operation and needs the exact wiring below.
Run the qualification helper from the repository checkout; it is an engineering
test tool, separate from the standalone SDK's normal project commands.

## USB-only NUCLEO-G491RE core soak

When there are no external wires, use [CoreEndurance](../../samples/CoreEndurance/README.md).
It exercises GC, scheduler, Task joins/cancellation and native callbacks; it
does not qualify external peripherals. The only console is the onboard ST-LINK
UART. No application GPIO or bus is opened.

```powershell
python tooling/qualify-core-endurance.py --sdk <installed-sdk> --dotnet <dotnet.exe> --output <new-external-folder> --seconds 7200 --execute --serial <selected-stlink-serial>
```

Omit `--execute` to build without contacting a board. Start with `--seconds 20`
in a separate folder before running for hours. The runner captures the console
before loading, requires the current build token, validates both device and
host durations, and updates `report.json` every ten seconds. `running` is not
`pass`. On Windows it prevents idle system sleep only while executing and
restores the execution-state request on exit; it does not change power plans.
Keep the USB cable attached and the capture process running.

The requested duration is a strict minimum on the host's monotonic clock.
The runner adds 2% execution margin (at least two seconds) to the firmware's
nominal duration and records each console line with a host timestamp. It does
not promote a nearly complete run to a pass or count time spent waiting after
the final device checkpoint. Thus `--seconds 7200` normally takes a little
more than two hours. Both durations are explicit in the report.

Heap checkpoints and sampled occupancy are separate metrics. The stack
watermark is a conservative post-initialization MSP bound, not boot stack use
or peripheral IRQ/DMA coverage. GC cycle timing covers explicit checkpoint
collections with interrupts enabled, not all implicit stress collections.

## NUCLEO-G491RE coexistence soak

The `coexistence` workload opens GPIO, USART1, SPI1, I2C1, ADC and PWM together.
Each cycle starts concurrent SPI/I2C DMA operations, exchanges UART data, reads
the GY-273 identity, exercises software-triggered EXTI and checks a live managed
workload under stress GC. It then disposes resources and checks heap stability,
native handles and pending continuations. The default duration is 30 minutes,
after 16 warmup cycles.

For a two-hour run use `--duration-seconds 7200` at both build and execution.
Build preparation is safe without a connected board. Do not execute it against
a USB-only board: the two loopbacks and HMC5883L below are required. The result
is `built` until a physical run completes; it must not be reported as a pass.
The console records live heap, largest free block, native handles and pending
continuations. Those checkpoints are not allocation peaks, IRQ-inclusive
stack watermarks or MCU GC pause measurements.

This workload requires an HMC5883L-compatible GY-273 that reports `H43` at I2C
address `0x1e`. A QMC5883-compatible module at another address is not a substitute
for this particular oracle.

| Function | Connection |
| --- | --- |
| USART1 loopback | PA9 TX to PA10 RX, Arduino D8 to D2 |
| SPI1 loopback | PB5 MOSI to PB4 MISO, Arduino D4 to D5 |
| GY-273 supply | VCC to 3V3, GND to GND |
| GY-273 I2C | SCL to PB8, SDA to PB9 |
| PWM output | PA8; leave unconnected for this test |
| ADC input | PA0; only range validity is checked, not voltage accuracy |
| SPI chip select | PA4; no external device or other connection |
| IRQ input | PC13, onboard button; EXTI is triggered by the test |
| Status LED | PA5, onboard LED |

Remove connections belonging to earlier ADS or PWM/ADC tests before applying
this wiring, with board power disconnected. Do not press the user button during
the test: an extra physical edge is correctly reported as an unexpected event.
Use [the pinout viewer](board-pinout.md) to locate these chip pins on connectors.

Build without detecting or flashing a board:

```powershell
python tooling/qualify-g491.py --test coexistence --duration-seconds 1800 --output D:/build/g491-coexistence
```

After separately confirming the target and wiring, an explicitly authorized
operator can resume that exact image with `--resume --execute --serial
"ST_LINK_SERIAL"`, keeping the same output, test and duration arguments.
Changing the duration requires a new build. A short run is not accepted as a
completed long soak. Console success must match the image's unique run token.

`qualification.json` distinguishes `built` from a physical `pass`. Keep the
console checkpoints, build hashes and wiring with a completed hardware record.
This test does not measure physical IRQ-inclusive stack peaks or MCU GC pauses;
those remain separate instrumentation work.

## Operator-assisted NUCLEO-G491RE fault tests

These tests need a person or an external adapter; they are not part of a soak.

`i2cstuck` uses a GY-273 on PB8/PB9 and one wire from GND. After the firmware
starts, LD2 turns on: short Arduino D14 (PB9, SDA) to GND within 60 seconds and
hold it. When LD2 turns off, remove the short within 60 seconds. The test checks
that an asynchronous transfer on the held bus ends, that the bus then refuses
transfers, and that reopening the device restores it. Only an open-drain signal
is shorted; never short SCL or a push-pull pin this way.

`uarterror` needs a 3.3 V USB-UART adapter: adapter TX to PA10 (Arduino D2)
instead of the PA9-PA10 loopback, and a common ground. Pass its port with
`--peer-port COMn`. The helper sends a burst at the wrong baud rate and then a
known pattern at 115200; the firmware must report the line error and then read
the pattern on the same open port. A 5 V adapter must not be used. The board's
RX/TX silk labels mark Arduino D0/D1, which are not USART1: use D2. Console
stage 214 reports how often PA10 was sampled low, which separates a wiring
problem (zero) from a firmware problem.

## Models and CI

`tooling/test-peripheral-boards.py --entries Coexistence` exercises concurrent
peripherals with production adapters and SDK doubles. Each managed entry runs
eight concurrent cycles. `--managed-repeats` controls how many complete
initialization/disposal cycles are checked. `--host-model` selects native-host
ESP SDK doubles; an ESP32-C6 RISC-V toolchain selects the RISC-V CPU model.

Large combined Debug fixtures can require explicit `--max-methods` and
`--model-flash-bytes` overrides. These are test budgets, not firmware size or
minimum MCU requirements. Runtime/ABI and production default budgets are unchanged.
