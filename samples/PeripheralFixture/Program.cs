using System;
using System.Device.Gpio;
using System.Device.Spi;
using System.Device.I2c;
using System.Device.Adc;
using System.Device.Pwm;
using System.IO.Ports;
using System.Threading.Tasks;
using NilFramework.Scheduling;
namespace NilFramework.Samples.PeripheralFixture;
public static partial class Program {
    public static int Devices() {
        using var controller=new GpioController();
        using var led=controller.OpenPin(Led,PinMode.Output);
        led.Write(PinValue.High);led.Write(PinValue.Low);
        byte[] tx=new byte[]{1,7,128,255},rx=new byte[4];
        using var spi=SpiDevice.Create(new SpiConnectionSettings(SpiBus,Cs){ClockFrequency=1000000});
        spi.TransferFullDuplex(new SpanByte(tx),new SpanByte(rx));
        for(int j=0;j<4;j++)if(rx[j]!=tx[j])return 1;
        using var i2c=I2cDevice.Create(new I2cConnectionSettings(I2cBus,0x48));
        var result=i2c.WriteRead(new SpanByte(new byte[]{0}),new SpanByte(rx));
        return result.Status==I2cTransferStatus.FullTransfer && result.BytesTransferred==5?255:2;
    }
    public static int Analog() {
        var controller=new AdcController();using var adc=controller.OpenChannel(0);
        using var pwm=PwmChannel.CreateFromPin(Pwm,1000,0);
        double ratio=adc.ReadRatio();if(ratio<0 || ratio>1)return 3;
        pwm.DutyCycle=ratio;pwm.Start();pwm.Stop();return 255;
    }
    public static int Serial() {
        using var port=new SerialPort("COM1",115200);port.ReadTimeout=100;port.WriteTimeout=100;
        port.Open();byte[] tx=new byte[]{1,7,128,255},rx=new byte[4];port.Write(tx,0,4);
        int received=0;while(received<4){int n=port.Read(rx,received,4-received);if(n<=0)return 4;received+=n;}
        for(int i=0;i<4;i++)if(tx[i]!=rx[i])return 5;return 255;
    }
    public static async Task<int> BusesAsync() {
        using var spi=SpiDevice.Create(new SpiConnectionSettings(SpiBus,Cs){ClockFrequency=1000000});
        using var i2c=I2cDevice.Create(new I2cConnectionSettings(I2cBus,0x48));
        byte[] tx=new byte[]{1,7,128,255},rx=new byte[4],reading=new byte[3];
        var first=spi.TransferFullDuplexAsync(new SpanByte(tx),new SpanByte(rx),100);
        var second=i2c.WriteReadAsync(new SpanByte(new byte[]{0}),new SpanByte(reading),100);
        await Task.WhenAll(first,second);var status=await second;
        for(int j=0;j<4;j++)if(tx[j]!=rx[j])return 6;
        return status.Status==I2cTransferStatus.FullTransfer && status.BytesTransferred==4?255:7;
    }
    public static int Async() {var task=BusesAsync();for(int j=0;j<1000 && !task.IsCompleted;j++)Scheduler.RunOnce();return task.Result;}
    public static int Run() {int n=Devices();if(n!=255)return n;n=Analog();return n!=255?n:Serial();}
}
