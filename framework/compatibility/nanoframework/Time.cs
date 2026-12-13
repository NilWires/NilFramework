using System;
namespace System {
    // Single-context profile: UTC is a stable epoch plus the monotonic platform clock.
    public readonly partial struct TimeSpan {
        private readonly long ticks;
        public TimeSpan(long ticks) { this.ticks=ticks; }
        public long Ticks => ticks;
        public double TotalMilliseconds {get{double value=ticks/10000.0;return value>922337203685477.0?922337203685477.0:value< -922337203685477.0?-922337203685477.0:value;}}
        public static TimeSpan Zero => new TimeSpan(0);
        public static TimeSpan FromTicks(long ticks) => new TimeSpan(ticks);
        public static TimeSpan FromMilliseconds(double value)=>Interval(value,TicksPerMillisecond);
    }
    public readonly partial struct DateTime {
        private readonly long ticks;
        public DateTime(long ticks) { if(ticks<0 || ticks>3155378975999999999L) throw new ArgumentOutOfRangeException("ticks"); this.ticks=ticks; }
        public long Ticks => ticks&0x3fffffffffffffffL;
        public static DateTime MinValue => new DateTime(0);
        public static DateTime UtcNow => new DateTime(NilFramework.Scheduling.Scheduler.UtcNowTicks,DateTimeKind.Utc);
    }
}
namespace System.Threading {
    public delegate void TimerCallback(object? state);
    public static class Timeout {
        public const int Infinite=-1;
        public static readonly TimeSpan InfiniteTimeSpan = new TimeSpan(-10000);
    }
    public sealed class Timer : IDisposable {
        private TimerCallback? callback; private object? state; private long due,period; private bool disposed;
        public Timer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)
            :this(RequireCallback(callback),state,Milliseconds(dueTime,"dueTime"),Milliseconds(period,"period")) { }
        private static TimerCallback RequireCallback(TimerCallback callback)=>callback??throw new ArgumentNullException("callback");
        private static int Milliseconds(TimeSpan value,string name) {
            // Convert in Int64, truncate sub-millisecond ticks and validate before narrowing.
            long milliseconds=value.Ticks/10000;
            if(milliseconds< -1 || milliseconds>int.MaxValue)throw new ArgumentOutOfRangeException(name);
            return (int)milliseconds;
        }
        public Timer(TimerCallback callback,object? state,int dueTime,int period) {
            if(callback==null) throw new ArgumentNullException("callback");
            this.callback=callback; this.state=state; Validate(dueTime,period);
            due=dueTime<0 ? long.MaxValue : checked(NilFramework.Scheduling.Scheduler.NowTicks+(long)dueTime*10000); this.period=period>0 ? (long)period*10000 : 0;
            NilFramework.Scheduling.Scheduler.Add(this);
        }
        private static void Validate(int dueTime,int period) { if(dueTime< -1 || period< -1) throw new ArgumentOutOfRangeException("dueTime"); }
        public bool Change(int dueTime,int period) {
            if(disposed) throw new InvalidOperationException("Timer is disposed."); Validate(dueTime,period);
            long next=dueTime<0 ? long.MaxValue : checked(NilFramework.Scheduling.Scheduler.NowTicks+(long)dueTime*10000);
            due=next; this.period=period>0 ? (long)period*10000 : 0; return true;
        }
        public bool Change(TimeSpan dueTime,TimeSpan period) {
            if(disposed)throw new InvalidOperationException("Timer is disposed.");
            return Change(Milliseconds(dueTime,"dueTime"),Milliseconds(period,"period"));
        }
        internal bool Fire(long now) {
            if(disposed || due==long.MaxValue || now<due) return false;
            // Coalesce missed periods. Update before invoking, so Change/Dispose in callback wins.
            due=period==0 ? long.MaxValue : checked(now+period);
            var handler=callback; var argument=state; handler!(argument); return true;
        }
        public void Dispose() { if(disposed) return; disposed=true; NilFramework.Scheduling.Scheduler.Remove(this); callback=null; state=null; }
    }
}
