# Hardware coverage

Consolidated 11 December 2026 from dated records of the project. A recorded
pass applies to that workload, firmware and wiring. It does not automatically
qualify a later change, every peripheral or the full board family.

| Board | Existing physical evidence | Still unqualified here |
| --- | --- | --- |
| NUCLEO-G491RE | C#/GC, GPIO/IRQ/debounce, UART, SPI/I2C DMA and recovery, ADC/PWM; ADS ready events; ST-LINK and serial debugging; installed 0.8.10 load/readback, C# breakpoint, managed fields and two source step-over stops; with 0.8.11, Step Into from a C# line into a C function and into a C# method, and Step Out back | Hours-long combined soak; measured IRQ-inclusive stack and GC pauses |
| Olimex RP2350-PICO2-XL | C#/GC/USB console, GPIO/IRQ, UART and 15-minute UART soak, SPI DMA cancel/timeout/restart, USB debugger | Latest installed release workflow after normal restart on this hardware; hours-long combined soak |
| Raspberry Pi Pico 2 | ROM/running-firmware loading and USB debugger | Full peripheral matrix and endurance |
| ESP32-C6-DevKitC-1 | C# startup, USB/UART loading, command-line hardware debug; console, experimental network and ILI9341/Presentation workloads | Installed-extension debug path, full peripheral matrix, endurance; radio/OpenThread hardware |
| SparkFun Thing Plus STM32F405 | USB loading, chip USB debug agent, LED | Full peripheral matrix and endurance |
| STM32H743 development profile | USB loading and chip USB debug agent | Full peripheral matrix and endurance |
| Remaining STM32/Nordic profiles | CPU models / vendor-header and SDK builds, as individually recorded | Physical boot/peripherals/debugger; no hardware claim |


Repeat only the scenarios invalidated by a relevant compiler/runtime/adapter,
profile, toolchain or editor change. Preserve previous receipts. Model results
must be labeled as such; they do not fill a physical-acceptance cell.
