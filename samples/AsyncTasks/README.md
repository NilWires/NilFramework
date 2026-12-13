# Concurrent asynchronous SPI and I2C

`TransferAsync` starts both operations before awaiting either. `WhenAny`
identifies the first completed task; `WhenAll` drains both before disposing
their devices. A winning task may be faulted or canceled. Observe the task's
result/exception, and keep buffers alive until completion.

The entry pumps `Scheduler.RunOnce` while waiting. This is a cooperative
execution model; do not replace the pump with a busy loop that does no work.

The supplied oracle expects SPI loopback and an I2C SDK model at address
`0x48` returning bytes `0x40`, `0x41`, `0x42`. That is not an ADS1115 protocol
example, despite the matching address. A real device requires its own register
commands and expected values. Native sources configure the routes before C#.
The STM32 fixture uses bus 1; the other supplied fixtures use bus 0.

Enable `NilFrameworkTasks` and `NilFrameworkDeviceTasks` before importing
the nanoFramework compatibility props. `native/pico.c` carries compile/link
fixture routes, not the Olimex board profile.

Run `tooling/test-tasks.py` with external `--output`, `--dotnet`, `--llvm-bin`
and `--arm-toolchain` paths. `--cases Devices` selects this example on ARM
and host CPU models in Debug/Release. The full suite also covers faults,
cancellation, combinators and capacity rollback. No board is contacted.
For compile/link-only Pico SDK validation, use `tooling/build-native-project.py`
with `--project samples/AsyncTasks/AsyncTasks.csproj --target rp2350` and
the SDK paths of your installation.
It generates ELF/UF2 without flashing.

For the prepared physical multi-peripheral workload and exact wiring see
[hardware qualification](../../docs/guides/hardware-qualification.md).
