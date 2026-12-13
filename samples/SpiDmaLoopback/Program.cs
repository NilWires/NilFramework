using System.Device.Spi;
using System.Runtime.InteropServices;
using NilFramework.Devices;

namespace NilFramework.Samples.SpiDmaLoopback;

public static class Program
{
    private const int Length = 1025; // 16 full 64-frame DMA chunks and a tail.
    // Test instrumentation only: observes actual DMA registers and runs GC.
    [DllImport("nilframework", EntryPoint="hex_dma_loopback_probe", CallingConvention=CallingConvention.Cdecl)]
    private static extern void Probe(int phase, int value);

    public static int Main(int iteration)
    {
        using var spi = SpiDevice.Create(new SpiConnectionSettings(0, -1)
        {
            ClockFrequency = 1_000_000, Mode = SpiMode.Mode0, DataBitLength = 8
        });
        var tx = new byte[Length];
        var rx = new byte[Length];
        for (int n = 0; n < tx.Length; n++) tx[n] = (byte)(n + iteration);
        using var transfer = spi.BeginTransferFullDuplex(tx, rx);
        Probe(0, 0);
        int work = 0;
        while (!transfer.Poll())
        {
            // Managed execution continues while the DMA request is pending.
            work++;
            Probe(1, work);
        }
        if (transfer.State != DeviceOperationState.Completed || transfer.NativeResult != 0)
            return -1;
        if (transfer.Transferred != Length || work == 0) return -2;
        Probe(2, transfer.Transferred);
        int mismatches = 0;
        for (int n = 0; n < tx.Length; n++)
            if (rx[n] != tx[n]) mismatches++;
        return mismatches;
    }
}
