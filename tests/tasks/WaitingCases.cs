using System;
using System.Threading;
using System.Threading.Tasks;
using NilFramework.Scheduling;
namespace NilFramework.Tests.Tasks;
public static partial class Cases
{
    private static void Drain(){for(int i=0;i<200 && Scheduler.PendingContinuations!=0;i++)Scheduler.RunOnce(1);}
    public static int WaitingCompletion()
    {
        var source=new TaskCompletionSource<int>();var pending=source.Task.WaitAsync(TimeSpan.FromSeconds(1));
        if(pending.IsCompleted)return 1;source.SetResult(42);Drain();if(!pending.IsCompletedSuccessfully || pending.Result!=42)return 2;
        using var cleanup=new CancellationTokenSource();var slots=new Task[16];for(int i=0;i<slots.Length;i++)slots[i]=Task.Delay(-1,cleanup.Token);cleanup.Cancel();Drain();
        return Scheduler.PendingContinuations==0?255:3;
    }
    public static int WaitingTimeout()
    {
        var source=new TaskCompletionSource<int>();var pending=source.Task.WaitAsync(TimeSpan.FromMilliseconds(5));
        Advance(4);Scheduler.RunOnce();if(pending.IsCompleted)return 1;
        Advance(1);Scheduler.RunOnce();Drain();try{pending.GetAwaiter().GetResult();return 2;}catch(TimeoutException){}
        if(source.Task.IsCompleted)return 3;source.SetResult(99);Drain();
        var zero=new TaskCompletionSource<int>().Task.WaitAsync(TimeSpan.Zero);if(!zero.IsFaulted)return 4;
        return Scheduler.PendingContinuations==0?255:5;
    }
    public static int WaitingCancellation()
    {
        using var cancel=new CancellationTokenSource();var source=new TaskCompletionSource<int>();var token=cancel.Token;
        var pending=source.Task.WaitAsync(TimeSpan.FromSeconds(1),token);cancel.Cancel();Scheduler.RunOnce();Drain();
        if(!pending.IsCanceled || source.Task.IsCompleted)return 1;
        try{pending.GetAwaiter().GetResult();return 2;}catch(OperationCanceledException error){if(error.CancellationToken!=token)return 3;}
        source.SetResult(7);Drain();
        if(Task.FromResult(4).WaitAsync(token).Result!=4)return 4;
        return Scheduler.PendingContinuations==0?255:5;
    }
    private static async Task<int> Configured(Task<int> source){await Task.CompletedTask.ConfigureAwait(true);return (await source.ConfigureAwait(false))+1;}
    public static int WaitingFaults()
    {
        var source=new TaskCompletionSource<int>();var error=new InvalidOperationException("original");
        var pending=source.Task.WaitAsync(TimeSpan.FromSeconds(1));source.SetException(error);Drain();
        try{pending.GetAwaiter().GetResult();return 1;}catch(InvalidOperationException actual){if(actual!=error)return 2;}
        var completion=new TaskCompletionSource<int>();var configured=Configured(completion.Task);completion.SetResult(41);Drain();
        if(configured.Result!=42)return 3;
        try{source.Task.WaitAsync(TimeSpan.FromMilliseconds(-2));return 4;}catch(ArgumentOutOfRangeException e){if(e.ParamName!="timeout")return 5;}
        return Scheduler.PendingContinuations==0?255:6;
    }

    public static int ManualEvents(){
        using var ready=new ManualResetEvent(false);
        if(ready.WaitOne(0))return 1;
        if(!ready.Set() || !ready.WaitOne(0) || !ready.WaitOne(0))return 2;
        if(!ready.Reset() || ready.WaitOne(0))return 3;
        using(var timer=new Timer(_=>ready.Set(),null,0,Timeout.Infinite)){
            if(!ready.WaitOne(100))return 4;
        }
        ready.Dispose();
        try{ready.Set();return 5;}catch(ObjectDisposedException){}
        try{ready.Reset();return 6;}catch(ObjectDisposedException){}
        try{ready.WaitOne(0);return 7;}catch(ObjectDisposedException){}
        using var initial=new ManualResetEvent(true);
        return initial.WaitOne(0)?255:8;
    }
    public static int AutoEvents(){
        using var ready=new AutoResetEvent(true);
        if(!ready.WaitOne(0) || ready.WaitOne(0))return 1;
        ready.Set();ready.Set();Collect();if(!ready.WaitOne(0) || ready.WaitOne(0))return 2;
        ready.Set();ready.Reset();if(ready.WaitOne(0))return 3;
        using(var timer=new Timer(_=>{Collect();ready.Set();},null,2,-1))if(!ready.WaitOne(20) || ready.WaitOne(0))return 4;
        if(ready.WaitOne(2))return 5;
        ready.Dispose();int errors=0;
        try{ready.Set();}catch(ObjectDisposedException){errors++;}
        try{ready.Reset();}catch(ObjectDisposedException){errors++;}
        try{ready.WaitOne(0);}catch(ObjectDisposedException){errors++;}
        return errors==3?255:6;
    }
    public static int MultipleEvents(){
        using var first=new AutoResetEvent(true);using var second=new AutoResetEvent(false);using var manual=new ManualResetEvent(true);
        WaitHandle[] handles={first,second,manual};
        if(WaitHandle.WaitAll(handles,0,false) || !first.WaitOne(0))return 1;
        first.Set();second.Set();Collect();if(!WaitHandle.WaitAll(handles,0,false) || first.WaitOne(0) || second.WaitOne(0) || !manual.WaitOne(0))return 2;
        first.Set();second.Set();if(WaitHandle.WaitAny(handles,0,false)!=0 || WaitHandle.WaitAny(handles,0,false)!=1 || WaitHandle.WaitAny(handles,0,false)!=2)return 3;
        manual.Reset();if(WaitHandle.WaitAny(handles,2,false)!=WaitHandle.WaitTimeout)return 4;
        first.Set();if(WaitHandle.WaitAll(handles,2,false) || !first.WaitOne(0))return 5;
        using(var timer=new Timer(_=>{first.Set();second.Set();manual.Set();Collect();},null,2,-1))if(!WaitHandle.WaitAll(handles,20,false))return 6;
        if(first.WaitOne(0) || second.WaitOne(0) || !manual.WaitOne(0))return 7;
        first.Set();second.Set();if(!WaitHandle.WaitAll(handles))return 8;
        if(WaitHandle.WaitAny(handles)!=2)return 9;
        // Snapshot keeps the original handle alive even if a callback replaces it.
        using var replacement=new ManualResetEvent(false);WaitHandle[] mutable={second};
        using(var timer=new Timer(_=>{mutable[0]=replacement;Collect();second.Set();},null,1,-1))if(WaitHandle.WaitAny(mutable,20,false)!=0)return 10;
        return !replacement.WaitOne(0) && !second.WaitOne(0)?255:11;
    }
    public static int MultipleEventErrors(){
        using var ready=new AutoResetEvent(true);using var absent=new AutoResetEvent(false);using var closed=new ManualResetEvent(true);closed.Dispose();
        int errors=0;
        try{WaitHandle.WaitAny(null!,0,false);}catch(ArgumentNullException){errors++;}
        try{WaitHandle.WaitAll(new WaitHandle[0],0,false);}catch(ArgumentException){errors++;}
        try{WaitHandle.WaitAny(new WaitHandle[]{ready,null!},0,false);}catch(ArgumentNullException){errors++;}
        try{WaitHandle.WaitAny(new WaitHandle[]{ready,closed},0,false);}catch(ObjectDisposedException){errors++;}
        try{WaitHandle.WaitAll(new WaitHandle[]{ready,ready},0,false);}catch(ArgumentException){errors++;}
        try{WaitHandle.WaitAny(new WaitHandle[]{ready},-2,false);}catch(ArgumentOutOfRangeException){errors++;}
        try{WaitHandle.WaitAny(new WaitHandle[]{ready},0,true);}catch(NotSupportedException){errors++;}
        try{WaitHandle.WaitAll(new WaitHandle[65],0,false);}catch(ArgumentException){errors++;}
        if(errors!=8 || !ready.WaitOne(0))return 1;
        ready.Set();if(WaitHandle.WaitAny(new WaitHandle[]{ready,ready},0,false)!=0 || ready.WaitOne(0))return 2;
        bool refused=false;
        using(var timer=new Timer(_=>{try{WaitHandle.WaitAny(new WaitHandle[]{absent},1,false);}catch(InvalidOperationException){refused=true;}},null,0,-1))Scheduler.RunOnce();
        if(!refused)return 3;
        using(var timer=new Timer(_=>absent.Dispose(),null,0,-1)){
            try{WaitHandle.WaitAll(new WaitHandle[]{absent},20,false);return 4;}catch(ObjectDisposedException){}
        }
        return 255;
    }
}
