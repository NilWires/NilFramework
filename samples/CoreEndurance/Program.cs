using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NilFramework.Interop;
using NilFramework.Scheduling;

namespace CoreEndurance;
public delegate int Transform(int left, int right);
public static class Program
{
    private const int DurationSeconds = 7200;
    private const int RunToken = 1;
    private static int posted;
    private sealed class Receiver
    {
        public int Add(int left, int right) => left + right;
        public int Fail(int left, int right) => throw new InvalidOperationException("expected callback failure");
    }
    [DllImport("nilframework", EntryPoint="core_soak_init", CallingConvention=CallingConvention.Cdecl)]
    private static extern int Initialize(int token, int duration);
    [DllImport("nilframework", EntryPoint="core_soak_snapshot", CallingConvention=CallingConvention.Cdecl)]
    private static extern int Snapshot(int round, int elapsed, int pending, int emit);
    [DllImport("nilframework", EntryPoint="core_soak_call", CallingConvention=CallingConvention.Cdecl)]
    private static extern int Call(int token, int left, int right, out int result);
    [DllImport("nilframework", EntryPoint="core_soak_sample", CallingConvention=CallingConvention.Cdecl)]
    private static extern void Sample();
    private static void Require(bool condition) { if (!condition) throw new InvalidOperationException("Core endurance failed"); }
    private static void Posted() { posted++; }
    private static async Task<int> Worker(int value, int delay)
    {
        byte[] bytes = new byte[257];
        bytes[0] = (byte)value;
        await Task.Delay(delay);
        GC.Collect();
        Require(bytes[0] == (byte)value);
        return value;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Cycle(int round)
    {
        var receiver = new Receiver();
        using (var registration = NativeCallback.Register<Transform>(receiver.Add))
        {
            GC.Collect();
            int status = Call(registration.Token, round, 7, out int result);
            registration.ThrowIfFailed(status);
            Require(result == round + 7);
        }
        if ((round & 15) == 0)
        {
            using var registration = NativeCallback.Register<Transform>(receiver.Fail);
            int status = Call(registration.Token, 1, 2, out int result);
            bool caught = false;
            try { registration.ThrowIfFailed(status); }
            catch (InvalidOperationException error) { caught = error.Message == "expected callback failure"; }
            Require(caught && result == 0);
        }
        var left = Worker(round, 1);
        var right = Worker(round + 1, 2);
        var joined = Task.WhenAll(left, right);
        Sample();
        while (!joined.IsCompleted) { Scheduler.RunOnce(); Thread.Sleep(1); }
        joined.GetAwaiter().GetResult();
        Require(left.Result == round && right.Result == round + 1);
        using (var cancellation = new CancellationTokenSource())
        {
            var task = Task.Delay(100, cancellation.Token);
            cancellation.Cancel();
            bool caught = false;
            try { task.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { caught = true; }
            Require(caught && task.IsCanceled);
        }
        int before = posted;
        Scheduler.Post(Posted);
        Scheduler.RunOnce();
        Require(posted == before + 1 && Scheduler.PendingContinuations == 0);
    }
    public static int Main()
    {
        for (int i = 0; i < 32; i++) Cycle(i);
        GC.Collect();
        Require(Initialize(RunToken, DurationSeconds) == 0);
        Require(Snapshot(0, 0, Scheduler.PendingContinuations, 1) == 0);
        long start = Scheduler.NowTicks;
        int round = 0, next = 10000;
        while (Scheduler.NowTicks - start < (long)DurationSeconds * 10000000)
        {
            Cycle(round++);
            int elapsed = (int)((Scheduler.NowTicks - start) / 10000);
            int emit = elapsed >= next ? 1 : 0;
            Require(Snapshot(round, elapsed, Scheduler.PendingContinuations, emit) == 0);
            if (emit != 0) next = elapsed + 10000;
        }
        Require(Snapshot(round, (int)((Scheduler.NowTicks - start) / 10000), Scheduler.PendingContinuations, 2) == 0);
        return 255;
    }
}
