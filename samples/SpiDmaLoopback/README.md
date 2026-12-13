# SPI DMA loopback

`Program.Main(int iteration)` sends 1025 bytes and checks the received bytes.
`BeginTransferFullDuplex` returns an operation whose `Poll` advances completion;
managed work can run while DMA is pending. Dispose the operation and device.

This engineering fixture calls native `hex_dma_loopback_probe` instrumentation;
it must be linked with its test backend. It is not a self-contained wizard
project. Do not remove the probe and keep claiming the same DMA observations.

The qualified Olimex route uses SPI0: GPIO7 MOSI to GPIO4 MISO. Connect only
these two pins for loopback, with USB disconnected, and leave chip select
disabled as the sample does. A different profile may use another route/bus.
Without loopback, received bytes are not expected to match.

For an application using `await`, see [AsyncTasks](../AsyncTasks/README.md).
