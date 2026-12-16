using System;
using NilFramework.Scheduling;

namespace System.Threading;

// Cooperative owner-context wait. No OS/kernel handle or additional thread.
public abstract class WaitHandle : IDisposable
{
    private bool disposed;

    protected WaitHandle() { }

    protected abstract bool IsSignaled { get; }

    protected virtual void ConsumeSignal() { }

    private bool TryAcquire()
    {
        if (!IsSignaled)
            return false;
        ConsumeSignal();
        return true;
    }

    public const int WaitTimeout = 258;

    protected void Validate()
    {
        if (disposed)
            throw new ObjectDisposedException("WaitHandle");
    }

    public virtual bool WaitOne() => WaitOne(Timeout.Infinite, false);

    public virtual bool WaitOne(int millisecondsTimeout) => WaitOne(millisecondsTimeout, false);

    public virtual bool WaitOne(int millisecondsTimeout, bool exitContext)
    {
        if (millisecondsTimeout < Timeout.Infinite)
            throw new ArgumentOutOfRangeException(nameof(millisecondsTimeout));
        if (exitContext)
            throw new NotSupportedException("Synchronization domains are outside the cooperative profile.");
        Validate();
        if (TryAcquire())
            return true;
        if (millisecondsTimeout == 0)
            return false;
        if (Scheduler.IsPumping)
            throw new InvalidOperationException("Blocking wait cannot reenter the scheduler.");
        long start = Scheduler.NowTicks;
        while (true)
        {
            Validate();
            if (TryAcquire())
                return true;
            if (
                millisecondsTimeout != Timeout.Infinite
                && Scheduler.NowTicks - start >= (long)millisecondsTimeout * TimeSpan.TicksPerMillisecond
            )
                return false;
            Scheduler.RunOnce();
            Validate();
            if (TryAcquire())
                return true;
            Thread.Sleep(1);
        }
    }

    public static bool WaitAll(WaitHandle[] waitHandles) => WaitAll(waitHandles, Timeout.Infinite, false);

    public static bool WaitAll(WaitHandle[] waitHandles, int millisecondsTimeout, bool exitContext) =>
        WaitMultiple(waitHandles, millisecondsTimeout, exitContext, true) != WaitTimeout;

    public static int WaitAny(WaitHandle[] waitHandles) => WaitAny(waitHandles, Timeout.Infinite, false);

    public static int WaitAny(WaitHandle[] waitHandles, int millisecondsTimeout, bool exitContext) =>
        WaitMultiple(waitHandles, millisecondsTimeout, exitContext, false);

    private static int WaitMultiple(WaitHandle[] waitHandles, int millisecondsTimeout, bool exitContext, bool all)
    {
        if (waitHandles == null)
            throw new ArgumentNullException(nameof(waitHandles));
        if (waitHandles.Length == 0 || waitHandles.Length > 64)
            throw new ArgumentException("Wait requires between 1 and 64 handles.", nameof(waitHandles));
        if (millisecondsTimeout < Timeout.Infinite)
            throw new ArgumentOutOfRangeException(nameof(millisecondsTimeout));
        if (exitContext)
            throw new NotSupportedException("Synchronization domains are outside the cooperative profile.");
        // Callbacks may mutate the caller's array while the scheduler is pumped.
        // Validate and retain an independent snapshot before consuming signals.
        var handles = new WaitHandle[waitHandles.Length];
        for (int i = 0; i < handles.Length; i++)
        {
            var handle = waitHandles[i];
            if (handle == null)
                throw new ArgumentNullException(nameof(waitHandles));
            handle.Validate();
            if (all)
                for (int j = 0; j < i; j++)
                    if (ReferenceEquals(handles[j], handle))
                        throw new ArgumentException("WaitAll cannot contain duplicate handles.", nameof(waitHandles));
            handles[i] = handle;
        }
        long start = Scheduler.NowTicks;
        while (true)
        {
            // Validate every member before acquiring any auto-reset signal.
            for (int i = 0; i < handles.Length; i++)
                handles[i].Validate();
            if (all)
            {
                bool ready = true;
                for (int i = 0; i < handles.Length; i++)
                    if (!handles[i].IsSignaled)
                        ready = false;
                if (ready)
                {
                    for (int i = 0; i < handles.Length; i++)
                        handles[i].ConsumeSignal();
                    return 0;
                }
            }
            else
                for (int i = 0; i < handles.Length; i++)
                    if (handles[i].TryAcquire())
                        return i;
            if (
                millisecondsTimeout != Timeout.Infinite
                && Scheduler.NowTicks - start >= (long)millisecondsTimeout * TimeSpan.TicksPerMillisecond
            )
                return WaitTimeout;
            if (Scheduler.IsPumping)
                throw new InvalidOperationException("Blocking wait cannot reenter the scheduler.");
            Scheduler.RunOnce();
            // Retry before sleeping: a callback may have delivered the signal.
            for (int i = 0; i < handles.Length; i++)
                handles[i].Validate();
            bool signaled = false;
            if (all)
            {
                signaled = true;
                for (int i = 0; i < handles.Length; i++)
                    if (!handles[i].IsSignaled)
                        signaled = false;
            }
            else
                for (int i = 0; i < handles.Length; i++)
                    if (handles[i].IsSignaled)
                        signaled = true;
            if (!signaled)
                Thread.Sleep(1);
        }
    }

    public void Close() => Dispose();

    public void Dispose()
    {
        disposed = true;
    }
}

internal sealed class CancellationWaitHandle : WaitHandle
{
    private readonly CancellationState state;

    internal CancellationWaitHandle(CancellationState state)
    {
        this.state = state;
    }

    protected override bool IsSignaled => state.Requested;
}

// Owner-context event. Set stays signaled until Reset; no kernel handle.
public sealed class ManualResetEvent : WaitHandle
{
    private bool signaled;

    public ManualResetEvent(bool initialState)
    {
        signaled = initialState;
    }

    protected override bool IsSignaled => signaled;

    public bool Set()
    {
        Validate();
        signaled = true;
        return true;
    }

    public bool Reset()
    {
        Validate();
        signaled = false;
        return true;
    }
}

// A single stored signal; repeated Set calls coalesce until one wait consumes it.
public sealed class AutoResetEvent : WaitHandle
{
    private bool signaled;

    public AutoResetEvent(bool initialState)
    {
        signaled = initialState;
    }

    protected override bool IsSignaled => signaled;

    protected override void ConsumeSignal()
    {
        signaled = false;
    }

    public bool Set()
    {
        Validate();
        signaled = true;
        return true;
    }

    public bool Reset()
    {
        Validate();
        signaled = false;
        return true;
    }
}
