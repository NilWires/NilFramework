using System;
namespace System.Diagnostics;
public class Stopwatch
{
    public static readonly long Frequency=TimeSpan.TicksPerSecond;
    public static readonly bool IsHighResolution=false;
    private long elapsed,started;
    private bool running;
    public bool IsRunning=>running;
    public static long GetTimestamp()=>NilFramework.Scheduling.Scheduler.NowTicks;
    public long ElapsedTicks=>elapsed+(running ? GetTimestamp()-started : 0);
    public long ElapsedMilliseconds=>ElapsedTicks/TimeSpan.TicksPerMillisecond;
    public TimeSpan Elapsed=>TimeSpan.FromTicks(ElapsedTicks);
    public void Start(){if(!running){started=GetTimestamp();running=true;}}
    public void Stop(){if(running){elapsed+=GetTimestamp()-started;running=false;}}
    public void Reset(){elapsed=started=0;running=false;}
    public void Restart(){elapsed=0;started=GetTimestamp();running=true;}
    public static Stopwatch StartNew(){var result=new Stopwatch();result.Start();return result;}
}
