# Peripheral release gates

The current scope is the core framework and peripheral development workflow.
Networking and radio remain a separate stage. Runtime ABI 5 is unchanged.
This checklist separates implemented software from board acceptance; passing a
model or linking a vendor SDK does not close an electrical or timing test.

The coexistence checkpoint of 20 November 2026
adds sustained model resource checks and a prepared 30-minute G491 hardware
workload. It does not add physical acceptance or a successful hosted CI run.

| Gate | Software coverage | Remaining physical acceptance |
| --- | --- | --- |
| 1. One device identity | Locked profile ID/version/revision/hash, chip and memory; generated native routes | Verify each physical target against its selected profile |
| 2. Consistent project selection | The configured `.csproj` selects its sibling device descriptor, including nested projects; mismatches fail | None for project selection itself |
| 3. Clean SDK project | Standalone installation, paths with spaces, early local props, chip `Pins`, Debug/Release C#/GC model | First boot on each purchased board |
| 4. Editor workflow | Modeled wizard/build/load/debug lifecycle; cancellation and failed-build refusal | Interactive installed-extension acceptance on each transport |
| 5. Preserve previous evidence | Dated Olimex and G491 records; no automatic promotion between validation levels | Repeat only when a relevant source/profile/tool change invalidates a result |
| 6. Peripheral failure handling | Pin ownership, IRQ/debounce, SPI/I2C DMA cancel/timeout/retry, ADC/PWM/UART cleanup contracts | Broader physical fault injection and timing |
| 7. Concurrent devices and GC | Concurrent SPI/I2C Task joins, cancellation, exceptions and repeated managed entry | Combined sensor/UART load under physical IRQ/DMA traffic |
| 8. Endurance and resources | Model stack/ownership checks; existing G491/GY-273 15-minute physical soak | Longer physical soak, measured IRQ-inclusive stack and GC pauses |
| 9. Other purchased boards | Per-board CPU execution, adapter compilation with real HAL types, vendor firmware links | Per-board boot, wiring, peripheral and debugger acceptance |
| 10. SDK release | Integrity-checked SDK/VSIX, new-project acceptance and CI configuration | CI run on the hosting service and supported-host acceptance before public release |

## Reproducible checks

`tooling/test-device-workflow.py --sdk-builds` creates new locked projects and
runs Debug/Release CPU-model and vendor firmware builds. It never flashes.
`tooling/test-peripheral-boards.py` exercises production adapters and generated
board routes with SDK doubles, including concurrent SPI/I2C and GPIO events.
`tooling/test-peripheral-board-builds.py` compiles STM32 adapters against pinned
vendor headers; it does not execute vendor HAL bodies.

`tooling/test-installed-device-project.py` installs a packaged SDK into a fresh
directory, creates a project in a path with spaces, verifies chip `Pins` and
executes C#/GC in Debug and Release on a CPU model. Its `--compile-only` mode is
a separate managed-build gate for CI hosts without a cross compiler. It does
not claim CPU execution. Toolchain overrides are explicit and local.

`tooling/test-debugger.py` uses real GDB/MI and a modeled CPU. Mixed USB debugger
checks use a modeled transport, not a physical USB device. VS Code API contract
tests do not drive the desktop interface.

The current files-only stage neither repeats nor extends physical validation.
See [validation levels](validation.md) before interpreting any result.

## Deferred: OTA firmware updates

Requested for a later stage; not implemented or scheduled in the current
peripheral acceptance work. Design the common update API and per-platform
bootloader/storage integration after the peripheral foundation is stable.
Include authenticated images, interrupted-update recovery, rollback after
failed boot, image/profile compatibility checks and Flash/RAM budgets. Keep
transport selection separate from image verification and activation.
