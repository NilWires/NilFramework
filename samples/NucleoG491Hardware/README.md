# NUCLEO-G491RE hardware qualification

Small C# workloads for the selected MB1367/G491RE profile. They exercise the
nanoFramework-compatible APIs through the actual STM32 HAL backend. No runtime
or ABI change is required. `trace.c` only provides test diagnostics over ST-LINK
VCOM and the explicit software EXTI stimulus.

## Wiring

Disconnect USB before moving a jumper. Use one test connection at a time.

| Test | Connection | Scope |
| --- | --- | --- |
| `led` | None | PA5/LD2 writes and input readback, live references across GC, repeated pin ownership |
| `button` | None; press/release B1 three times after stage 20 | PC13 physical edges, ValueChanged, 50 ms debounce setting, scheduler delivery |
| `irq` | None; leave B1 alone | Software EXTI13 requests enter the real NVIC/HAL path; timed debounce suppression, delayed delivery, unsubscribe/resubscribe |
| `uart` | D8 (PA9 TX) to D2 (PA10 RX) | USART1 loopback, DataReceived, finite read timeout, repeated open/close |
| `spi` | D4 (PB5 MOSI) to D5 (PB4 MISO) | SPI1 synchronous and Task/DMA loopback, GC and repeated disposal |
| `recovery` | Same D4 to D5 jumper | DMA cancellation, 1 ms timeout, restart, native-handle and continuation cleanup |
| `analog` | D7 (PA8 PWM) to A0 (PA0 ADC) | TIM1/ADC1 routing, 0%/100% output levels and repeated open/close |
| `i2c` | PB9 SDA / PB8 SCL and GND to the dedicated 0x48 peer | Register read/write, repeated START, Task/DMA, NACK and cleanup; a peer is required |
| `adsirq` | Same ADS power/I2C; ALERT to PA4 (CN7-32), A0 may float | Real conversion-ready edges, driver events, GC, unsubscribe/resubscribe, disposal and pin reuse |
| `ads1115` | VCC to 3V3, GND/ADDR/A0 to GND, SCL to PB8, SDA to PB9; ALERT unused | Grounded-input reads, conversion-rate family evidence and pinned nanoFramework driver |
| `gy273` | VCC to 3V3, GND to GND, SCL to D15/PB8, SDA to D14/PB9; DRDY unused | HMC identity and repeated-start DMA; HMC raw XYZ sampling after identity match |
| `i2cfault` | Same GY-273 wiring | Missing-address NACK, active RX DMA cancellation/timeout, same-instance recovery and buffer ownership |
| `soak` | Same GY-273 wiring | 15-minute HMC/I2C/DMA/Task/GC endurance workload with resource checkpoints |

ST-LINK VCOM uses its existing board route and is not the user USART1 loopback.
Do not bridge D0/D1 for this test. With the ST-LINK USB connector at the top and
components facing you, the two single-row Arduino digital headers are on the
right, inside the long double-row ST morpho header. D8 is the bottom pin of the
upper digital header; the lower header runs D7 through D0 from top to bottom.
Confirm labels against [ST UM2505](https://www.st.com/resource/en/user_manual/um2505-stm32g4-nucleo64-boards-mb1367-stmicroelectronics.pdf#page=30).

## Build and execute

From the repository root, with prepared .NET/LLVM/Arm GCC and matched STM32 SDKs:

```powershell
python tooling/qualify-g491.py --test led --output D:/work/g491-led
python tooling/qualify-g491.py --test led --output D:/work/g491-led --resume --serial <ST-LINK-serial> --execute
```

The first command builds only. The second verifies the build inputs, image and
selected MCU, opens the selected VCOM reader before reset, loads the firmware
and records the result. Use a fresh output for another test. `--resume` reuses
the verified external project snapshot; create a new output to pick up source
changes. Keep other boards connected if needed: hardware operations select the
explicit ST-LINK serial, not the first device found.

Each output contains the pinned project, build report, ELF/debug map, native
load receipt, `console.txt` and `qualification.json`. Success requires both the
managed stage-99 marker and native `result=255 status=0`; successful flashing
alone is insufficient. The external source snapshot receives a random boot token;
only output after that build's token is accepted, so a previous image's startup
messages cannot satisfy the test. Older pre-token outputs require a fresh build.

## Interpretation

The button test requires at least two accepted physical edges and ends early
after six. It is bounded to 60 seconds. The automatic IRQ test independently
checks two requests 5 ms apart with a 50 ms holdoff and delayed scheduler
delivery, then eight requests with zero holdoff. Software-triggered interrupts
are not electrical transitions or measured switch-bounce waveforms.

UART performs 64 transfers of 64 bytes, including a read-timeout check in each
round. SPI performs 32 synchronous, 32 polled-DMA and 32 Task/DMA transfers of
128 bytes. Recovery performs 16 cancel/timeout/success cycles with 512-byte
buffers at 62.5 kHz; each terminal operation must release its native handles.
Analog checks 32 PWM/ADC reopen cycles at endpoint duty values; it does not
measure PWM period accuracy, intermediate duty linearity or ADC calibration.
I2C performs 32 identity/write/Task-read/NACK cycles against the separately
programmed register-memory peer in `tests/fixtures/pico2-i2c-peer`. It is a
physical bus test, not a claim that a particular sensor library was validated.
GY-273 first probes HMC address 0x1e and requires the H43 identification bytes.
If that address NACKs, it reads register 0x0d at address 0x0d as a possible
QMC-compatible candidate. The latter is weak identification, not proof of chip
authenticity, and receives no configuration writes. An H43 match permits a
15 Hz normal-mode HMC acquisition, twelve raw XYZ samples and a checked standby
write. This direct API qualification does not claim calibration or compass accuracy.

The soak performs 16 warmup cycles, then runs for at least 900000 device-clock
milliseconds. Each cycle reopens I2C, checks H43, starts normal acquisition,
waits for data, reads through Task/DMA, checks a live object across GC, enters
sensor standby and closes the device. A full collection precedes each resource
check. Payload growth above 256 bytes, more than two additional live objects,
a loss of more than 512 bytes in the largest free block, retained native handles
or pending continuations fail the test relative to the warmed baseline.
Telemetry is emitted every ten seconds and streamed to `console-live.txt`.
Completion also requires the build-specific boot token and native success;
reset, incomplete telemetry and counter rewinds invalidate soak analysis.

Heap observations are checkpoints, not peak-memory bounds. Stable checkpoints
and successful disposal are short-run evidence, not a long-duration leak proof.
Flash and RAM section/reservation values refer to each linked workload and
include its selected native services, configured arena and reserved stack.


## I2C fault recovery

Run `--test i2cfault` with the same runner and GY-273 wiring. Four warmup and
32 measured cycles check synchronous/asynchronous address NACK at 0x1f,
cancellation during active 512-byte RX DMA, a 40 ms transfer timeout, and
successful H43 reads on the same I2cDevice after each failure. A subsequent
Task read must succeed. DMA registers establish that RX was active before
cancellation/timeout; after completion, sentinel buffers must remain unchanged
across GC, scheduler pumping and a 60 ms wait. Resource checkpoints require
zero retained handles/continuations and bounded post-collection heap use.

G0/G4 adapter recovery clears an interrupted exclusive-controller bus with
nine open-drain SCL clocks and STOP after DMA is quiescent. Permanently held
lines fail within a bounded interval; this does not promise recovery from
external electrical faults or support multi-controller bus arbitration.


## ADS grounded-input qualification

The runner's `--test ads1115` mode materializes SHA-256-checked sources from
`tests/compatibility/nanoframework-events.lock.json` and its declared dependency
closure. The unmodified nanoFramework ADS1115 driver, Device.Model attributes
and UnitsNet ElectricPotential sources are compiled into the external test
project; their exact revisions/licenses are recorded in `source-dependencies.json`.
No upstream build scripts are executed.

Connect VCC to 3V3 (CN7-16), GND to CN10-9, SCL to PB8 (CN10-3), SDA to PB9
(CN10-5), ADDR to GND and A0 to another GND (for example CN7-20). Keep ALERT
unconnected. Disconnect USB while changing connections. This workload does not
validate conversion-ready interrupts, absolute accuracy or nonzero input gain.

An initial Task/DMA register read checks the address. Test-only native HAL
polling measures the lowest data-rate encoding without managed allocation/GC
latency; the fixture distinguishes ADS1015-like (128 SPS) and ADS1115-like (8 SPS)
behavior at the lowest rate encoding. This is family evidence, not a unique chip ID or authenticity
check. Subsequent functional register reads use C# Task/DMA; the unmodified
driver reads A0 in single-shot mode and converts raw values through UnitsNet.
On an ADS1015-like target, left-justified raw data and voltage conversion can
be exercised through this driver, but its ADS1115 DataRate names do not describe
the actual ADS1015 rates; this is not full ADS1015 driver qualification.
The zero-input tolerance is +/-10 mV at the configured +/-4.096 V range.
Eight driver open/dispose cycles and explicit GC/resource checks follow.


## ADS conversion-ready events

Use `--test adsirq` after connecting ALERT to PA4 (CN7-32). With USB at the top
and components facing you, CN7 is the long left morpho header; pin 32 is the
fourth pin from the bottom in its inner/even column. The A0-to-GND wire may be
reused as ALERT-to-PA4: absolute analog readings are not acceptance criteria for
this event test. Keep ADDR grounded and power the module at 3V3.

The unmodified pinned nanoFramework driver configures ALERT as InputPullUp,
enables conversion-ready mode and forwards falling edges through the scheduler
to `AlertReadyAsserted`. The lowest rate encoding is selected; it means 8 SPS on
ADS1115 and 128 SPS on ADS1015-like devices. This fixture does not reinterpret
the driver's ADS1115 rate names as ADS1015 API guarantees.

Five cycles check event arrival before and after GC, silence of the user delegate
while unsubscribed, renewed delivery after resubscription, no callbacks after
disposal, zero retained handles/continuations, no dropped GPIO events and pin reuse.
The first cycle establishes the post-collection resource baseline. A deadline
failure is recorded rather than replacing physical edges with software stimuli.
