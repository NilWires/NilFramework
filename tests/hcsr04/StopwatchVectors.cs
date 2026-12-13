using System;
using System.Diagnostics;
using System.Threading;
namespace HcsrTests;
public static class StopwatchVectors
{
    static void Check(bool value){if(!value)throw new InvalidOperationException("Stopwatch contract");}
    public static int Run()
    {
        Check(Stopwatch.Frequency>0);
        var watch=new Stopwatch();Check(!watch.IsRunning && watch.ElapsedTicks==0 && watch.Elapsed==TimeSpan.Zero);
        long first=Stopwatch.GetTimestamp();watch.Start();watch.Start();Thread.Sleep(1);watch.Stop();
        long elapsed=watch.ElapsedTicks;Check(elapsed>0 && !watch.IsRunning && Stopwatch.GetTimestamp()>=first);
        Thread.Sleep(1);watch.Stop();Check(watch.ElapsedTicks==elapsed);
        watch.Start();Thread.Sleep(1);watch.Stop();Check(watch.ElapsedTicks>elapsed && watch.ElapsedMilliseconds>=2);
        watch.Reset();Check(watch.ElapsedTicks==0 && !watch.IsRunning);
        watch.Restart();Check(watch.IsRunning);watch.Reset();Check(!watch.IsRunning && watch.ElapsedTicks==0);
        var started=Stopwatch.StartNew();Check(started.IsRunning);started.Stop();
#if HCSR_MODEL
        var utc=DateTime.UtcNow;
        try
        {
            watch.Start();long before=watch.ElapsedTicks;
            NilFramework.Scheduling.Scheduler.SetUtcNow(new DateTime(utc.Ticks+TimeSpan.TicksPerDay));
            long after=watch.ElapsedTicks;
            Check(after>=before && after-before<TimeSpan.TicksPerMillisecond*10);
            Check(Stopwatch.Frequency==TimeSpan.TicksPerSecond && !Stopwatch.IsHighResolution);
        }
        finally{NilFramework.Scheduling.Scheduler.SetUtcNow(utc);}
#endif
        return 255;
    }
}
