using System.Device.Spi;

namespace NilFramework.Samples.SpiLoopback;

// Olimex EXT1: GPIO7/MOSI pin 18 -> GPIO4/MISO pin 12. SPI0 SCK=GPIO6.
// External wire loopback, no slave device and no chip select.
public static class Program
{
    public static int Main(int iteration)
    {
        using var spi = SpiDevice.Create(new SpiConnectionSettings(0, -1)
        {
            ClockFrequency = 1_000_000,
            Mode = SpiMode.Mode0,
            DataBitLength = 8
        });
        var tx = new byte[256];
        var rx = new byte[256];
        // Every transfer contains all 256 byte values. Constant/floating MISO
        // cannot pass. Rotate the pattern to detect stale receive buffers.
        for (int n = 0; n < tx.Length; n++) tx[n] = (byte)(n + iteration);
        spi.TransferFullDuplex(tx, rx);
        int mismatches = 0;
        for (int n = 0; n < tx.Length; n++)
            if (rx[n] != tx[n]) mismatches++;
        return mismatches;
    }
}
