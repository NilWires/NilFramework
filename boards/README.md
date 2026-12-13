# Board profiles

The public board picker lists four boards:

- `esp32-c6-devkitc-1-n8` � ESP32-C6-DevKitC-1-N8.
- `nucleo-g491re` — ST NUCLEO-G491RE.
- `olimex-rp2350-pico2-xl` — Olimex RP2350-PICO2-XL.
- `raspberry-pi-pico-2` — Raspberry Pi Pico 2 (RP2350A, 4 MiB flash).

`registry/index.json` declares the public selection in `selectable`. The picker uses
only the latest version for each selected board. Historical and development
registry entries remain available for restoring existing project locks; their
presence does not mean hardware acceptance.

`development/` contains generic chip configurations and model fixtures, not
additional supported boards. Existing fixture IDs remain usable by build tools.
`chips/` describes chip capabilities; `peripherals/` contains backend fixtures;
`discovery.json` contains detection rules, not the public board list.

The Pico 2 flash boot settings follow the official Pico SDK 2.2.0 `pico2.h`
(W25Q080 boot stage, divider 2). `PICO2_SDK` names that board configuration,
not an asserted flash component marking. Its profile does not claim a physical
test. Peripheral pins are selected by application configuration; no bus is
reserved by default. GPIO23, GPIO24 and GPIO29 belong to onboard power circuitry.

External catalogs may declare their own `selectable` list. Legacy catalogs without
this field inherit the SDK public selection. Explicit profile IDs and locked
versions remain resolvable independently of the picker.

## Catalog distribution

The authoritative public catalog lives in `boards/registry/` in this repository.
The VS Code extension fetches the catalog at a pinned Git commit independently
of extension updates. Only indexed JSON data enters the verified catalog cache;
framework source files are not installed as catalog content. Standalone private
registries and existing project locks remain supported.

Run `python boards/registry/validate.py` to check catalog hashes and data contracts.
