# Pico 2 I2C register-memory peer

Dedicated native Pico SDK test firmware for a physical master. This is not a
sensor driver, a NilFramework slave API, or a replacement for sensor validation.
Loading it replaces the selected Pico's firmware; no other board should be selected.

- I2C0 address: `0x48` (7-bit).
- SDA: GP4; SCL: GP5. Internal pull-ups are enabled.
- Registers `0x00..0x03`: read-only ASCII `NIL1`.
- Writable bytes: `0x20..0xff`; one-byte register pointer, auto-increment/wrap.
- STOP/repeated START resets address-byte parsing but preserves the read pointer.
- The USB console prints the peer description after initialization.

With both boards unpowered, connect common GND and the corresponding SDA/SCL
signals. Normal I2C wiring needs external pull-ups to **3.3 V**, not 5 V. Keep
leads short. Board connectors and exact jumper positions must be checked before
connecting; GP numbers are not physical header positions.

## Build

Use the pinned Pico SDK/toolchain from NilFramework's tool preparation. Keep
the build outside the checkout:

```powershell
cmake -S tests/fixtures/pico2-i2c-peer -B D:/work/pico2-i2c-peer -G Ninja -DPICO_BOARD=pico2 -DPICO_PLATFORM=rp2350-arm-s -DPICO_SDK_PATH=<sdk-path> -DPICO_TOOLCHAIN_PATH=<arm-toolchain-path> -Dpicotool_DIR=<picotool-path>
cmake --build D:/work/pico2-i2c-peer
```

`nil_i2c_peer.uf2` is the load image. The protocol can also be checked without
hardware by compiling/running `protocol_test.c` with a host C11 compiler. That
test covers register identity, write/read, repeated-start parsing, read-only
protection and pointer wrap; it does not emulate the I2C peripheral or IRQs.

The G491 C# workload is `python tooling/qualify-g491.py --test i2c --output <fresh-external-folder>`.
It checks synchronous identity/read/write, Task/DMA reads, missing-address NACK,
reopen/recovery and handle cleanup. Building either image does not flash hardware.
