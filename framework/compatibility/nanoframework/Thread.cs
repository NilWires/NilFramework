using System;
using System.Runtime.InteropServices;

namespace System.Threading;

// The single-context profile exposes a finite synchronous driver wait, not
// managed threads. Native SDK tasks may yield; managed callbacks do not reenter.
public sealed class Thread
{
    private Thread() { }
    private static Thread current;
    // Identity of this serialized managed context, not an OS/native SDK task.
    public static Thread CurrentThread=>current??(current=new Thread());
    /// <summary>Gets the number of the thread; there is one managed thread, number 1.</summary>
    public int ManagedThreadId=>1;
    public System.Globalization.CultureInfo CurrentCulture {get=>System.Globalization.CultureInfo.InvariantCulture;set=>System.Globalization.CultureInfo.Select(value);}

    public static void Sleep(TimeSpan timeout)
    {
        long milliseconds=timeout.Ticks/TimeSpan.TicksPerMillisecond;
        if(milliseconds< -1 || milliseconds>int.MaxValue)throw new ArgumentOutOfRangeException(nameof(timeout));
        Sleep((int)milliseconds);
    }

    public static void Sleep(int millisecondsTimeout)
    {
        if (millisecondsTimeout < -1)
            throw new ArgumentOutOfRangeException(nameof(millisecondsTimeout));
        if (millisecondsTimeout == Timeout.Infinite)
            throw new NotSupportedException("Infinite thread suspension is outside this profile.");
        if (SleepNative(millisecondsTimeout) < 0)
            throw new InvalidOperationException("Platform sleep failed.");
    }

    // A project with NilFrameworkParkOnInfiniteSleep has its calls of Sleep(Timeout.Infinite) directed here by
    // the compiler. Main stays in this loop; handlers, timers and continuations run from it. A handler cannot
    // park: nothing else would run.
    internal static void Park(int millisecondsTimeout)
    {
        if (NilFramework.Scheduling.Scheduler.IsPumping)
            throw new NotSupportedException("Infinite thread suspension is outside this profile.");
        while (true)
            if (NilFramework.Scheduling.Scheduler.RunOnce() == 0 && SleepNative(1) < 0)
                throw new InvalidOperationException("Platform sleep failed.");
    }

    [DllImport("nilframework", EntryPoint = "hex_thread_sleep_ms", CallingConvention = CallingConvention.Cdecl)]
    private static extern int SleepNative(int milliseconds);
}
