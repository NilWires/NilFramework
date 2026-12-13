# USB-only G491 core endurance

This engineering workload needs only NUCLEO-G491RE and its ST-LINK USB cable.
It does not open GPIO, ADC, PWM, SPI, I2C or an application UART. The on-board
ST-LINK console and SysTick remain active. External peripheral endurance is a
separate workload in [hardware qualification](../../docs/guides/hardware-qualification.md).

Each cycle creates suspended async methods, joins them, cancels a delay, posts
a scheduler callback, exercises native C → C# callbacks and exception cleanup,
disposes registrations, allocates arrays and checks roots across GC.
After warmup, every cycle checks native handles, pending continuations and
retained heap/free-block stability.

`probe.c` is test instrumentation, not a runtime/ABI change. It reports:

- Retained heap and largest free block after collection.
- Occupied arena sampled at selected workload points, not an exhaustive peak.
- MSP watermark since initialization, including a conservative 256-byte guard
  and subsequent stack use/interrupts. Boot before initialization is excluded;
  SysTick is not representative of a peripheral IRQ/DMA storm.
- Maximum DWT cycle count of the explicit checkpoint collections, with IRQs
  enabled. Implicit stress collections are not all timed. Convert cycles using
  the reported CPU frequency; do not call this an all-collections worst case.

Build/run with `tooling/qualify-core-endurance.py`. Its duration and per-build
token are embedded into the copied project. Evidence goes outside the checkout.
No board is flashed without `--execute` and the selected ST-LINK serial.

`--seconds` is the minimum host-observed workload duration. The generated
firmware runs for an additional 2% (at least two seconds), so independent
MCU/host clocks do not normally end the workload just short of that minimum.
This is extra execution time, not a relaxed duration gate. The host still
refuses any capture shorter than the requested duration, measured between
receipt of the baseline and final checkpoint. `console-timestamps.jsonl`
retains the per-line monotonic and UTC timestamps for timing analysis.
