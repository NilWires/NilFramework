using System.Device.Gpio;
using System.Device.Spi;
using System.Device.I2c;
using System.Runtime.InteropServices;
using NilFramework.Devices;
namespace NilFramework.Samples.DevicesDemo;

// Illustrative pin routing, not a confirmed board or a device-specific protocol.
// Native startup waits for explicit enable before executing peripheral code.
public static partial class Program
{
#if !NILFRAMEWORK_APP_CONFIG
    private const int LedPin=2,SpiBus=0,SpiCs=17,SpiClock=1000000,SpiBits=8,I2cBus=0,I2cAddress=0x30;
    private const SpiMode SpiModeValue=SpiMode.Mode0;
    private const I2cBusSpeed I2cSpeed=I2cBusSpeed.FastMode;
#endif
    [DllImport("nilframework",EntryPoint="hex_demo_checkpoint",CallingConvention=CallingConvention.Cdecl)]
    private static extern void Checkpoint(int phase);
    [DllImport("nilframework",EntryPoint="hex_demo_service",CallingConvention=CallingConvention.Cdecl)]
    private static extern void Service();

    public static int Main(int iteration)
    {
        Checkpoint(0);
        using var gpio=new GpioController();
        using var led=gpio.OpenPin(LedPin,PinMode.Output);
        led.Write((iteration&1)!=0);
        using var spi=SpiDevice.Create(new SpiConnectionSettings(SpiBus,SpiCs) {
            ClockFrequency=SpiClock,Mode=SpiModeValue,DataBitLength=SpiBits
        });
        using var i2c=I2cDevice.Create(new I2cConnectionSettings(I2cBus,I2cAddress,I2cSpeed));
        Checkpoint(1);

        // Sync operations use the same devices as the subsequent DMA requests.
        var command=new byte[] {0x10,(byte)iteration};
        var reply=new byte[4];
        spi.Write(command);
        I2cTransferResult initial=i2c.WriteRead(command,reply);
        if (initial.Status!=I2cTransferStatus.FullTransfer)
            return -100-(int)initial.Status;

        var tx=new byte[160]; var rx=new byte[160];
        var register=new byte[] {0x20,(byte)iteration}; var sensor=new byte[80];
        for (int n=0;n<tx.Length;n++) tx[n]=(byte)(n+iteration);
        Checkpoint(2);
        using (var spiTransfer=spi.BeginTransferFullDuplex(tx,rx))
        using (var i2cTransfer=i2c.BeginWriteRead(register,sensor))
        {
            Checkpoint(3);
            bool spiDone=false,i2cDone=false;
            while (!spiDone || !i2cDone)
            {
                if (!spiDone) spiDone=spiTransfer.Poll();
                if (!i2cDone) i2cDone=i2cTransfer.Poll();
                Service();
                Checkpoint(4);
            }
            if (spiTransfer.State!=DeviceOperationState.Completed || spiTransfer.NativeResult!=0)
                return -200+spiTransfer.NativeResult;
            if (i2cTransfer.State!=DeviceOperationState.Completed || i2cTransfer.NativeResult!=1)
                return -300+i2cTransfer.NativeResult;
            if (spiTransfer.Transferred!=tx.Length || i2cTransfer.Transferred!=register.Length+sensor.Length)
                return -400;
        }
        Checkpoint(5);
        int checksum=(int)led.Read();
        for (int n=0;n<rx.Length;n++) checksum+=rx[n];
        for (int n=0;n<sensor.Length;n++) checksum+=sensor[n];
        return checksum+reply[0]+reply[1]+reply[2]+reply[3];
    }
}
