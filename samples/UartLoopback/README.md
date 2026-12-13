# UART loopback

`Program.Run` opens application port `COM1`, writes a line and reads it back
with a timeout. It returns 255 on success. `COM1` is the MCU's logical UART,
not the Windows COM number of its USB console.

The native startup/profile must configure the UART route. On the qualified
NUCLEO-G491RE route, connect PA9 TX (Arduino D8) to PA10 RX (Arduino D2),
with USB disconnected. The ST-LINK console uses a separate route; leave it
available for diagnostics. Remove other loopback wires before changing tests.

The fixture's model supplies loopback; a physical board needs the wire.
The engineering runner `tooling/test-uart.py` tests the real adapters with SDK
doubles, including timeouts and cleanup. This is separate from electrical
acceptance.
