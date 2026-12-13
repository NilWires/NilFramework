# NilFramework Board Catalog

Versioned, data-only profiles for NilFramework device projects.

Profiles describe the chip, memory, supported pin routes and connection methods.
They are not firmware, executable build scripts, or a claim of electrical validation.
The current pin routes originate from software fixture configurations; consult the
board schematic and the NilFramework acceptance report before hardware use.

A project pins the registry Git commit, board/version/revision, and canonical
profile SHA-256. Catalog updates never silently change an existing project.
New layouts using an already qualified backend can be added without updating the
VS Code extension. A new MCU/backend or unsupported transport requires an SDK update.

## Contributing

Add a new profile version and an index entry. Keep existing versions immutable.
Use a different revision identifier for a changed PCB revision. Do not commit
secrets, local filesystem paths, probe serial numbers, or machine-specific COM ports.
Run `python boards/registry/validate.py` from the repository root.
Private product catalogs use the same format and Git Credential Manager authentication.

This catalog and its validator live with the framework. The device tool fetches
only `boards/registry/index.json` and the indexed JSON profiles from a pinned Git
commit. Existing standalone catalog URLs and locks remain supported.
The repository is the source; clients cache a validated data-only snapshot.

## Vendor references

- STM32 Nucleo: https://www.st.com/en/evaluation-tools/stm32-nucleo-boards.html
- SparkFun STM32 Thing Plus: https://github.com/sparkfun/STM32_Thing_Plus
- Olimex RP2350-PICO2-XL: https://www.olimex.com/Products/RaspberryPi/PICO/RP2350-PICO2-XL/
- Raspberry Pi Pico 2: https://www.raspberrypi.com/products/raspberry-pi-pico-2/
- ESP32-C6-DevKitC-1: https://docs.espressif.com/projects/esp-dev-kits/en/latest/esp32c6/esp32-c6-devkitc-1/user_guide.html
- Nordic nRF54L15 DK: https://www.nordicsemi.com/Products/Development-hardware/nRF54L15-DK
