using System;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Device.Spi;
using System.Device.I2c;
using NilFramework.Scheduling;
namespace NilFramework.Tests.Tasks;
public static partial class Cases {
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_advance")]private static extern void Advance(int milliseconds);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_channels")]private static extern int Channels();
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_handles")]private static extern int Handles();
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_collect")]private static extern void Collect();
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_pause")]private static extern void Pause(int paused);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_error")]private static extern void InjectError();
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_clear_trace")]private static extern void ClearTrace();
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_stage")]private static extern void Stage(int stage);
    private static int effects;
    private static async Task<int> Compute(Task<int> input) {
        string kept="rooted";long wide=0x123456789abcL;
        try {await Task.Yield();int value=await input;await Task.Yield();return kept=="rooted" && wide==0x123456789abcL ? value+2 : -1;}
        finally {effects++;}
    }
    public static int Core() {
        effects=0;var source=new TaskCompletionSource<int>();var task=Compute(source.Task);
        Scheduler.RunOnce();if(task.IsCompleted || effects!=0)return 1;
        try{int ignored=task.Result;return 4;}catch(InvalidOperationException){}
        source.SetResult(40);if(task.IsCompleted || source.TrySetResult(50))return 2;
        for(int i=0;i<20 && !task.IsCompleted;i++)Scheduler.RunOnce(1);
        if(task.Result!=42 || effects!=1 || Scheduler.PendingContinuations!=0)return 3;
        return 255;
    }
    private static async Task<int> Catch(Task<int> input,Exception error) {
        try {await Task.Yield();return await input;}
        catch(InvalidOperationException e){if(e!=error)throw;return 73;}
        finally {effects++;}
    }
    public static int Faults() {
        effects=0;var source=new TaskCompletionSource<int>();var error=new InvalidOperationException("original");var task=Catch(source.Task,error);
        Scheduler.RunOnce();source.SetException(error);Scheduler.RunOnce();
        if(task.Result!=73 || effects!=1)return 1;
        var failed=Compute(Task.FromException<int>(error));Scheduler.RunOnce();
        if(!failed.IsFaulted || failed.Exception!.InnerException!=error)return 2;
        try{failed.GetAwaiter().GetResult();return 3;}catch(InvalidOperationException e){if(e!=error)return 4;}
        var cancelled=new TaskCompletionSource<int>();var next=Compute(cancelled.Task);cancelled.SetCanceled();Scheduler.RunOnce();
        if(!next.IsCanceled || next.Exception!=null)return 5;
        try{next.GetAwaiter().GetResult();return 6;}catch(OperationCanceledException){}
        return Scheduler.PendingContinuations==0 ? 255 : 7;
    }
    private static void Increment(){effects++;}
    private static void Reenter(){try{Scheduler.RunOnce();effects=-100;}catch(InvalidOperationException){effects++;}}
    public static int Capacity() {
        effects=0;var source=new TaskCompletionSource<int>();
        for(int i=0;i<64;i++)source.Task.GetAwaiter().OnCompleted(Increment);
        try{Scheduler.Post(Increment);return 1;}catch(InvalidOperationException){}
        if(Scheduler.ReadyContinuations!=0 || Scheduler.PendingContinuations!=64)return 2;
        source.SetResult(5);if(effects!=0 || Scheduler.ReadyContinuations!=64)return 3;
        Scheduler.RunOnce(1);if(effects!=1)return 4;
        Scheduler.Post(Reenter);for(int i=0;i<100 && Scheduler.PendingContinuations!=0;i++)Scheduler.RunOnce(1);
        if(effects!=65)return 5;
        using var cancel=new CancellationTokenSource();var delays=new Task[16];
        for(int i=0;i<16;i++)delays[i]=Task.Delay(-1,cancel.Token);
        try{Task.Delay(1);return 6;}catch(InvalidOperationException){}
        cancel.Cancel();Scheduler.RunOnce();for(int i=0;i<16;i++)if(!delays[i].IsCanceled)return 7;
        var delay=Task.Delay(5);Advance(4);Scheduler.RunOnce();if(delay.IsCompleted)return 8;
        Advance(1);Scheduler.RunOnce();if(!delay.IsCompletedSuccessfully)return 9;
        if(!Task.Delay(0,cancel.Token).IsCanceled)return 10;
        return Scheduler.PendingContinuations==0 ? 255 : 11;
    }
    public static int Devices(){return NilFramework.Samples.AsyncTasks.Program.Main();}
    private static async Task<int> FailureRun() {
        using var spi=SpiDevice.Create(new SpiConnectionSettings(0));
        byte[] tx=new byte[64],rx=new byte[64];
        using var cancel=new CancellationTokenSource();
        Stage(1);Pause(1);var canceled=spi.TransferFullDuplexAsync(new SpanByte(tx),new SpanByte(rx),100,cancel.Token);
        Collect();if(Channels()!=2 || Handles()<4)return 1;cancel.Cancel();
        try{await canceled;return 2;}catch(OperationCanceledException){}
        Stage(2);if(!canceled.IsCanceled || Channels()!=0 || Handles()!=0)return 3;
        // Same bus and buffers can be reused immediately after the await.
        var timeout=spi.TransferFullDuplexAsync(new SpanByte(tx),new SpanByte(rx),0);
        try{await timeout;return 4;}catch(TimeoutException){}
        Stage(3);if(!timeout.IsFaulted || Channels()!=0 || Handles()!=0)return 5;
        var failure=spi.TransferFullDuplexAsync(new SpanByte(tx),new SpanByte(rx),100);
        InjectError();Pause(0);
        try{await failure;return 6;}catch(InvalidOperationException){}
        Stage(4);if(Channels()!=0 || Handles()!=0)return 7;
        for(int i=0;i<8;i++) {
            Stage(100+i);ClearTrace();tx[0]=(byte)i;await spi.TransferFullDuplexAsync(new SpanByte(tx),new SpanByte(rx),100);
            if(rx[0]!=i || Channels()!=0 || Handles()!=0)return 8;
        }
        Stage(200);using var i2c=I2cDevice.Create(new I2cConnectionSettings(0,0x48));
        Pause(1);using var cancelI2c=new CancellationTokenSource();
        var i2cCanceled=i2c.ReadAsync(new SpanByte(rx),100,cancelI2c.Token);cancelI2c.Cancel();
        try{await i2cCanceled;return 9;}catch(OperationCanceledException){}
        if(Channels()!=0 || Handles()!=0)return 10;
        Pause(0);var result=await i2c.ReadAsync(new SpanByte(rx),100);
        if(result.Status!=I2cTransferStatus.FullTransfer || result.BytesTransferred!=64 || rx[0]!=0x40 || Channels()!=0)return 11;
        return 255;
    }
    public static int DeferredDeviceFailures(){return DeviceFailures();}
    public static int DeviceFailures() {
        var task=FailureRun();for(int i=0;i<1000 && !task.IsCompleted;i++)Scheduler.RunOnce(1);
        return task.Result;
    }
    private interface IMutate{int Next();}
    private struct Counter:IMutate{public int Value;public int Next(){return ++Value;}}
    private sealed class Reference:IMutate{public int Next(){return 88;}}
    private static int Invoke<T>(ref T value)where T:IMutate{return value.Next();}
    public static int Constrained() {
        Counter value=default;Reference reference=new Reference();
        if(Invoke(ref value)!=1 || Invoke(ref value)!=2 || value.Value!=2 || Invoke(ref reference)!=88)return 1;
        reference=null!;try{Invoke(ref reference);return 2;}catch(NullReferenceException){}
        return 255;
    }
    private static int turns,timerTurns,order;
    private static void Flood(){turns++;if(turns<20)Scheduler.Post(Flood);}
    private static void Tick(object? state){timerTurns++;}
    private static void First(){order=order*10+1;}
    private static void Second(){order=order*10+2;}
    private static void Throw(){throw new InvalidOperationException("posted");}
    public static int Fairness() {
        turns=timerTurns=order=0;
        Scheduler.Post(First);Scheduler.Post(Second);Scheduler.RunOnce(1);
        if(order!=1)return 1;Scheduler.RunOnce(1);if(order!=12)return 2;
        Scheduler.Post(Throw);try{Scheduler.RunOnce();return 3;}catch(InvalidOperationException){}
        if(Scheduler.PendingContinuations!=0)return 4;
        using var timer=new Timer(Tick,null,0,1);Scheduler.Post(Flood);
        for(int i=0;i<100 && turns<20;i++){Advance(1);Scheduler.RunOnce(1);}
        if(turns!=20 || timerTurns==0 || Scheduler.PendingContinuations!=0)return 5;
        return 255;
    }
}
