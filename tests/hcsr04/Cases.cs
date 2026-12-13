using System;
using System.Device.Gpio;
using System.Runtime.InteropServices;
using System.Threading;
using Iot.Device.Hcsr04;
namespace HcsrTests;
public static class Cases
{
    static void Check(bool value){if(!value)throw new InvalidOperationException("HCSR04 assertion");}
    static bool Near(double value,double expected)=>Math.Abs(value-expected)<0.05;
    [DllImport("nilframework",EntryPoint="hcsr_configure",CallingConvention=CallingConvention.Cdecl)] static extern void Configure(int scenario,int pulse,int single);
    [DllImport("nilframework",EntryPoint="hcsr_triggers",CallingConvention=CallingConvention.Cdecl)] static extern int Triggers();
    [DllImport("nilframework",EntryPoint="hcsr_spacing",CallingConvention=CallingConvention.Cdecl)] static extern int Spacing();
    [DllImport("nilframework",EntryPoint="hcsr_last_sleep",CallingConvention=CallingConvention.Cdecl)] static extern int LastSleep();
    public static int Measurements()
    {
        Configure(0,1000,0);
        using var controller=new GpioController(PinNumberingScheme.Logical);
        using var sensor=new Hcsr04(controller,16,17,false);
        Check(sensor.TryGetDistance(out var distance) && Near(distance.Centimeters,17.15));
        Check(Near(sensor.Distance.Centimeters,17.15) && Triggers()==2 && Spacing()>=60000 && Spacing()<120000);
        GC.Collect();sensor.Dispose();sensor.Dispose();
        Check(!controller.IsPinOpen(16) && !controller.IsPinOpen(17));
        using var reopened=controller.OpenPin(16,PinMode.Output);
        return 255;
    }
    public static int SinglePin()
    {
        Configure(0,2000,1);using var sensor=new Hcsr04(16,16);
        Check(sensor.TryGetDistance(out var result) && Near(result.Centimeters,34.3));
        Check(sensor.TryGetDistance(out result) && Near(result.Centimeters,34.3) && Triggers()==2);
        return 255;
    }
    public static int Timeouts()
    {
        Configure(1,0,0);using var controller=new GpioController();using var sensor=new Hcsr04(controller,16,17,false);
        Check(!sensor.TryGetDistance(out var result) && result.Value==0 && Triggers()==1);
        Configure(2,0,0);Check(!sensor.TryGetDistance(out result) && result.Value==0 && Triggers()==1);
        Configure(0,500,0);Check(sensor.TryGetDistance(out result) && Near(result.Centimeters,8.575));
        return 255;
    }
    public static int Retries()
    {
        Configure(1,0,0);using var sensor=new Hcsr04(16,17);
        bool failed=false;try{_ = sensor.Distance;}catch(InvalidOperationException){failed=true;}
        Check(failed && Triggers()==10);return 255;
    }
    public static int ApiContracts()
    {
        Configure(0,1000,0);
        PinValue high=42;object boxed=PinValue.High;
        Check(high==PinValue.High && high!=PinValue.Low && high.Equals(boxed) && high.GetHashCode()==PinValue.High.GetHashCode());
        Check(PinValue.High.ToString()=="High" && PinValue.Low.ToString()=="Low");
        bool rejected=false;try{using var invalid=new GpioController(PinNumberingScheme.Board);}catch(NotSupportedException){rejected=true;}Check(rejected);
        Thread.Sleep(TimeSpan.FromTicks(19999));Check(LastSleep()==1);
        Thread.Sleep(TimeSpan.FromTicks(-9999));Check(LastSleep()==0);
        rejected=false;try{Thread.Sleep(TimeSpan.MaxValue);}catch(ArgumentOutOfRangeException){rejected=true;}Check(rejected);
        rejected=false;try{Thread.Sleep(TimeSpan.FromMilliseconds(-1));}catch(NotSupportedException){rejected=true;}Check(rejected);
        return 255;
    }
}
