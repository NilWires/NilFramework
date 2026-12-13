using System.Device.Gpio;
using System.Device.I2c;
using System.Runtime.InteropServices;
using NilFramework.Networking;
using NilFramework.Scheduling;
namespace NilFramework.Samples.ThreadNode;
public static class Program {
    [DllImport("nilframework",EntryPoint="hex_ot_demo_service",CallingConvention=CallingConvention.Cdecl)]private static extern int Service();
    [DllImport("nilframework",EntryPoint="hex_ot_demo_warmup",CallingConvention=CallingConvention.Cdecl)]private static extern void Warmup();
    public static int Main() {
        using var gpio=new GpioController();using var relay=gpio.OpenPin(10,PinMode.Output);
        relay.Write(PinValue.Low);
        using var sensor=I2cDevice.Create(new I2cConnectionSettings(0,0x23,I2cBusSpeed.FastMode));
        sensor.WriteByte(0x10);Warmup(); // BH1750 high-resolution: wait for first measurement.
        using var thread=OpenThreadNode.OpenStored(61631);
        using var app=new RelaySensorNode(thread,relay,sensor);
        while(Service()!=0){thread.Poll(1);Scheduler.RunOnce(1);}
        return 255;
    }
}
