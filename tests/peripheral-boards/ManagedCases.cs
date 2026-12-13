using System;
using System.Device.Gpio;
using System.Device.Spi;
using System.Device.I2c;
using System.Device.Adc;
using System.Device.Pwm;
using System.IO.Ports;
using System.Runtime.InteropServices;
using NilFramework.Scheduling;
namespace NilFramework.Samples.PeripheralFixture;
public static partial class Program {
    [DllImport("nilframework",EntryPoint="hex_fixture_edge",CallingConvention=CallingConvention.Cdecl)] private static extern void Raise(int level);
    [DllImport("nilframework",EntryPoint="hex_fixture_advance",CallingConvention=CallingConvention.Cdecl)] private static extern void Advance(int milliseconds);
    [DllImport("nilframework",EntryPoint="hex_fixture_collect",CallingConvention=CallingConvention.Cdecl)] private static extern void Collect();
    private sealed class Sink {
        internal int count;
        internal void OnEdge(object sender,PinValueChangedEventArgs args){count++;}
        internal void Fail(object sender,PinValueChangedEventArgs args){throw new InvalidOperationException("fixture IRQ callback");}
    }
    public static int ExtraPins(){
#if NILFRAMEWORK_ESP32
        using var gpio=new GpioController();
        using(var first=gpio.OpenPin(22,PinMode.Output))using(var second=gpio.OpenPin(23,PinMode.Output)){
            first.Write(PinValue.High);second.Write(PinValue.Low);
            if(first.GetPinMode()!=PinMode.Output || second.GetPinMode()!=PinMode.Output)return 1;
        }
        foreach(int pin in new[]{8,9,12,13,14,15,16,17,24}){
            try{using var forbidden=gpio.OpenPin(pin,PinMode.Output);return 2;}catch(ArgumentException){}
        }
#endif
        return 255;
    }
    public static int Coexistence() {
        using var gpio=new GpioController();
        using var led=gpio.OpenPin(Led,PinMode.Output);
        using var input=gpio.OpenPin(Input,PinMode.Input);
        var sink=new Sink();input.ValueChanged+=sink.OnEdge;
        using var spi=SpiDevice.Create(new SpiConnectionSettings(SpiBus,Cs){ClockFrequency=1000000});
        using var i2c=I2cDevice.Create(new I2cConnectionSettings(I2cBus,0x48));
        using var adc=new AdcController().OpenChannel(0);
        using var pwm=PwmChannel.CreateFromPin(Pwm,1000,0.5);
        using var port=new SerialPort("COM1",115200);
        port.ReadTimeout=100;port.WriteTimeout=100;port.Open();pwm.Start();
        byte[] tx=new byte[]{1,7,128,255},rx=new byte[4],serial=new byte[4],reading=new byte[3];
        for(int round=0;round<8;round++) {
            tx[0]=(byte)round;
            var first=spi.TransferFullDuplexAsync(new SpanByte(tx),new SpanByte(rx),100);
            var second=i2c.WriteReadAsync(new SpanByte(new byte[]{0}),new SpanByte(reading),100);
            port.Write(tx,0,4);int received=0;
            while(received<4){int n=port.Read(serial,received,4-received);if(n<=0)return 31;received+=n;}
            double ratio=adc.ReadRatio();if(ratio<0 || ratio>1)return 32;
            pwm.DutyCycle=ratio;led.Write((round&1)==0?PinValue.High:PinValue.Low);
            Raise(round&1);Collect();
            for(int tick=0;tick<1000 && (!first.IsCompleted || !second.IsCompleted);tick++)Scheduler.RunOnce();
            Scheduler.RunOnce();first.GetAwaiter().GetResult();var status=second.Result;
            if(status.Status!=I2cTransferStatus.FullTransfer || status.BytesTransferred!=4)return 33;
            for(int j=0;j<4;j++)if(rx[j]!=tx[j] || serial[j]!=tx[j])return 34;
            if(Scheduler.PendingContinuations!=0 || Scheduler.DroppedGpioEvents!=0)return 35;
        }
        input.ValueChanged-=sink.OnEdge;pwm.Stop();
        return sink.count>=7?255:36;
    }
    public static int Events() {
        using var gpio=new GpioController();using var input=gpio.OpenPin(Input,PinMode.Input);
        var sink=new Sink();input.DebounceTimeout=TimeSpan.FromMilliseconds(1000);
        input.ValueChanged+=sink.OnEdge;Raise(1);Collect();Scheduler.RunOnce();if(sink.count!=1)return 21;
        Raise(0);Scheduler.RunOnce();if(sink.count!=1)return 22;
        Advance(2000);Raise(1);Collect();Scheduler.RunOnce();if(sink.count!=2)return 23;
        input.ValueChanged-=sink.OnEdge;Raise(0);Scheduler.RunOnce();if(sink.count!=2)return 24;
        input.DebounceTimeout=TimeSpan.Zero;input.ValueChanged+=sink.Fail;
        bool caught=false;try{Raise(1);Scheduler.RunOnce();}catch(InvalidOperationException){caught=true;}
        input.ValueChanged-=sink.Fail;return caught?255:25;
    }
}
