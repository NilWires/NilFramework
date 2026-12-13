# Board pinouts

Run **NilFramework: Show Board Pinout** from the VS Code Command Palette or the
board icon in the Devices view title. It uses the open project's pinned profile.
Without a project, select a configured/catalog board. Opening the viewer does
not detect, halt, reset or flash hardware, and does not change the project lock.

Search by MCU signal, connector, Arduino label or configured role: `PA4`, `CN7`,
`A2`, `GND`, `SPI`. Contacts show physical numbers, MCU signals, C# GPIO numbers,
configured roles, cross-references and reservation notes. View the board from
the component side, with ST-LINK USB at the top. CN7 is the long left morpho
header and CN10 the right header; connector headings describe column ordering.

## NUCLEO-G491RE

All 108 contacts are mapped: CN7/CN10 (38 each), Arduino CN5 (10), CN6 (8),
CN8 (6) and CN9 (8). Ground, supply, reference and reset contacts are distinct
from GPIOs. Examples:

| Contact | Signal | Cross-reference / configured role |
| --- | --- | --- |
| CN7-16 | 3V3 | Arduino CN6-4 |
| CN7-20 | GND | Ground |
| CN7-32 | PA4 / C# GPIO 4 | A2 / CN8-3; GPIO |
| CN10-3 | PB8 | D15 / CN5-10; I2C1 SCL |
| CN10-5 | PB9 | D14 / CN5-9; I2C1 SDA |
| CN9-5 | PB5 | D4; selected SPI1 MOSI |
| CN9-6 | PB4 | D5; selected SPI1 MISO |

Slash-separated signals are solder-bridge-dependent alternatives, not simultaneous
connections. A4/A5, D0/D1 and several morpho contacts require actual assembly
verification. The viewer does not guess modified board routing. Configured roles
are a software subset, not every MCU alternate function or physical validation
of every pin. Map source: [ST UM2505 Rev 7, Tables 15-16](https://www.st.com/resource/en/user_manual/um2505-stm32g4-nucleo64-boards-mb1367-stmicroelectronics.pdf).

## Profile source and versions

The editable source is [boards/nucleo-g491re.json](../../boards/nucleo-g491re.json).
It owns the SDK routes, clock, memory, reservations and connector metadata. The
peripheral catalog references it; the older C-only generator receives an
in-memory projection. Registry snapshots are generated, not manually maintained.

After changing a released profile, bump its version and run
`python tooling/sync-board-profiles.py --write`. CI runs the command without
`--write` to reject stale snapshots. Existing version hashes are immutable.
Version 1.0.0 remains available; new projects default to the latest semantic version.

Version 1.1.0 adds connector metadata with unchanged SDK hardware configuration.
An older 1.0.0 project can view this metadata only when its revision, memory and
complete hardware routes match exactly. The viewer labels both versions and
keeps the original build lock/hash. Custom or changed routes do not silently
receive an incompatible map. Other boards require their own connector metadata;
missing maps produce an explicit error. Runtime and ABI are unaffected.

Hardware-free JSON reports:

```text
nilframework-device pinout --board nucleo-g491re
nilframework-device pinout --project D:/Projects/MyDevice
```

See [the device tool](debugging.md#the-device-tool) for how to start it.
