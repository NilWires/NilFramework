using System;
using System.Device.Gpio;
using System.Diagnostics;
using System.Threading;
namespace NilFramework.Samples.TimingContracts;
public static class Program
{
    public static int Main()
    {
        PinValue value=42;
        if(value!=PinValue.High || value==PinValue.Low || value.ToString()!="High")return 1;
        var watch=Stopwatch.StartNew();
        Thread.Sleep(TimeSpan.FromTicks(19999));
        watch.Stop();
        if(watch.IsRunning || watch.ElapsedMilliseconds!=1)return 2;
        GC.Collect();
        if(watch.Elapsed.Ticks!=10000 || Stopwatch.Frequency!=TimeSpan.TicksPerSecond)return 3;
        return 255;
    }
}
