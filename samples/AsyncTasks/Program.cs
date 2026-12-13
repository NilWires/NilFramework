using System;
using System.Device.Spi;
using System.Device.I2c;
using System.Threading.Tasks;
using NilFramework.Scheduling;
namespace NilFramework.Samples.AsyncTasks;
public static class Program {
#if NILFRAMEWORK_STM32_NATIVE_BSP
    private const int SpiBus=1,I2cBus=1;
#else
    private const int SpiBus=0,I2cBus=0;
#endif
    // The native application configures bus pin routes before entering managed code.
    public static async Task<int> TransferAsync() {
        using var spi=SpiDevice.Create(new SpiConnectionSettings(SpiBus));
        using var i2c=I2cDevice.Create(new I2cConnectionSettings(I2cBus,0x48));
        byte[] tx=new byte[137],rx=new byte[137],register=new byte[]{1},reading=new byte[3];
        for(int i=0;i<tx.Length;i++)tx[i]=(byte)i;
        Task spiTask=spi.TransferFullDuplexAsync(new SpanByte(tx),new SpanByte(rx),100);
        Task<I2cTransferResult> i2cTask=i2c.WriteReadAsync(new SpanByte(register),new SpanByte(reading),100);
        // Both operations are pending; neither await blocks the scheduler.
        Task first=await Task.WhenAny(spiTask,i2cTask);
        // WhenAny returns the winning task, including a faulted/canceled winner.
        // WhenAll still drains both operations before devices leave their using scope.
        await Task.WhenAll(spiTask,i2cTask);
        I2cTransferResult result=await i2cTask;
        if(result.Status!=I2cTransferStatus.FullTransfer || result.BytesTransferred!=4)return 1;
        // SDK model supplies SPI loopback and I2C bytes 0x40, 0x41, 0x42.
        for(int i=0;i<tx.Length;i++)if(tx[i]!=rx[i])return 2;
        return reading[0]==0x40 && reading[2]==0x42 ? 255 : 3;
    }
    public static int Main() {
        var task=TransferAsync();
        for(int i=0;i<500 && !task.IsCompleted;i++)Scheduler.RunOnce();
        return task.Result;
    }
}
