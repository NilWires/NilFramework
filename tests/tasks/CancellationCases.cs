using System;
using System.Threading;
using System.Threading.Tasks;
using NilFramework.Scheduling;
namespace NilFramework.Tests.Tasks;
public static partial class Cases
{
    public static int CancellationCallbacks()
    {
        int bits=0,order=0;using var source=new CancellationTokenSource();var token=source.Token;
        var first=token.Register(()=>order=order*10+1);
        var removed=token.Register(()=>order=order*10+2);var copy=removed;copy.Dispose();removed.Dispose();
        var third=token.Register(callback:state=>order=order*10+(int)state!,state:3);
        source.Cancel();if(order==31 && token.IsCancellationRequested)bits|=1;
        source.Cancel();if(order==31)bits|=2;
        token.Register(()=>order=order*10+4);if(order==314)bits|=4;
        first.Dispose();third.Dispose();if(!first.Unregister() && !third.Unregister())bits|=8;
        if(token==source.Token && token!=CancellationToken.None && !new CancellationToken(false).CanBeCanceled)bits|=16;
        try{token.ThrowIfCancellationRequested();}catch(OperationCanceledException error){if(error.CancellationToken==token)bits|=32;}
        try{CancellationToken.None.Register((Action)null!);}catch(ArgumentNullException error){if(error.ParamName=="callback")bits|=64;}
        int none=0;using(var unused=CancellationToken.None.Register(()=>none++)){}if(none==0 && new CancellationToken(true).IsCancellationRequested)bits|=128;
        return bits;
    }
    public static int CancellationFaults()
    {
        int bits=0,order=0;using var source=new CancellationTokenSource();
        var a=new InvalidOperationException("a");var b=new ArgumentException("b");
        source.Token.Register(()=>{order=order*10+1;throw a;});source.Token.Register(()=>{order=order*10+2;throw b;});
        try{source.Cancel();}catch(AggregateException error){if(error.InnerExceptions.Count==2 && error.InnerExceptions[0]==b && error.InnerExceptions[1]==a)bits|=1;}
        if(order==21 && source.IsCancellationRequested)bits|=2;
        source.Cancel();if(order==21)bits|=4;
        using var immediate=new CancellationTokenSource();immediate.Token.Register(()=>order=999);immediate.Token.Register(()=>throw a);
        try{immediate.Cancel(true);}catch(InvalidOperationException error){if(error==a && order==21)bits|=8;}
        if(immediate.IsCancellationRequested)bits|=16;
        using var current=new CancellationTokenSource();CancellationTokenRegistration later=default;
        later=current.Token.Register(()=>order=999);current.Token.Register(()=>later.Dispose());current.Cancel();if(order==21)bits|=32;
        using var nested=new CancellationTokenSource();int count=0;nested.Token.Register(()=>{nested.Token.Register(()=>count++);nested.Cancel();count++;});nested.Cancel();if(count==2)bits|=64;
        source.Dispose();try{source.Cancel();}catch(ObjectDisposedException){bits|=128;}
        return bits;
    }
    public static int CancellationLinked()
    {
        int bits=0;using var first=new CancellationTokenSource();using var second=new CancellationTokenSource();
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(first.Token,second.Token);
        int fired=0;linked.Token.Register(()=>fired++);second.Cancel();if(linked.IsCancellationRequested && !first.IsCancellationRequested && fired==1)bits|=1;
        first.Cancel();if(fired==1)bits|=2;
        using var requested=CancellationTokenSource.CreateLinkedTokenSource(new CancellationToken(true),CancellationToken.None);if(requested.IsCancellationRequested)bits|=4;
        using var parent=new CancellationTokenSource();var child=CancellationTokenSource.CreateLinkedTokenSource(parent.Token);var token=child.Token;child.Dispose();parent.Cancel();if(!token.IsCancellationRequested)bits|=8;
        var source=new CancellationTokenSource();var saved=source.Token;source.Dispose();int after=0;using(var registration=saved.Register(()=>after++)){}if(after==0 && saved.CanBeCanceled)bits|=16;
        try{_=source.Token;}catch(ObjectDisposedException){bits|=32;}
        try{CancellationTokenSource.CreateLinkedTokenSource(new CancellationToken[0]);}catch(ArgumentException error){if(error.ParamName==null)bits|=64;}
        try{CancellationTokenSource.CreateLinkedTokenSource((CancellationToken[])null!);}catch(ArgumentNullException error){if(error.ParamName=="tokens")bits|=128;}
        return bits;
    }
    public static int CancellationTimers()
    {
        using var source=new CancellationTokenSource();var token=source.Token;
        int fired=0;token.Register(()=>fired++);source.CancelAfter(10);Advance(9);Scheduler.RunOnce();if(fired!=0)return 1;
        source.CancelAfter(5);Advance(4);Scheduler.RunOnce();if(fired!=0)return 2;
        Advance(1);Scheduler.RunOnce();if(fired!=1 || !token.IsCancellationRequested)return 3;
        source.CancelAfter(0);Scheduler.RunOnce();if(fired!=1)return 4;
        using var never=new CancellationTokenSource(10);never.CancelAfter(Timeout.Infinite);Advance(20);Scheduler.RunOnce();if(never.IsCancellationRequested)return 5;
        for(int i=0;i<40;i++){using var temporary=new CancellationTokenSource();temporary.CancelAfter(1);temporary.CancelAfter(-1);}
        using var spans=new CancellationTokenSource(TimeSpan.FromMilliseconds(5));Advance(5);Scheduler.RunOnce();if(!spans.IsCancellationRequested)return 6;
        using var cancel=new CancellationTokenSource();var delay=Task.Delay(TimeSpan.FromSeconds(1),cancel.Token);cancel.Cancel();if(!delay.IsCanceled)return 7;
        try{delay.GetAwaiter().GetResult();return 8;}catch(OperationCanceledException error){if(error.CancellationToken!=cancel.Token)return 9;}
        var tasks=new Task[16];using var capacity=new CancellationTokenSource();for(int i=0;i<16;i++)tasks[i]=Task.Delay(-1,capacity.Token);capacity.Cancel();
        using var next=new CancellationTokenSource();var another=Task.Delay(-1,next.Token);next.Cancel();if(!another.IsCanceled)return 10;
        Scheduler.RunOnce();return Scheduler.PendingContinuations==0?255:11;
    }
    public static int CancellationCapacity()
    {
        using var source=new CancellationTokenSource();var registrations=new CancellationTokenRegistration[64];int count=0;
        for(int i=0;i<64;i++)registrations[i]=source.Token.Register(()=>count++);
        try{source.Token.Register(()=>count++);return 1;}catch(InvalidOperationException){}
        for(int i=0;i<64;i++)registrations[i].Dispose();
        using var registration=source.Token.Register(()=>count++);source.Cancel();Collect();
        return count==1?255:2;
    }
    public static int TaskCancellationIdentity()
    {
        int bits=0;var token=new CancellationToken(true);var task=Task.FromCanceled<int>(token);
        if(task.IsCanceled && task.Exception==null)bits|=1;
        try{_=task.Result;}catch(OperationCanceledException error){if(error.CancellationToken==token)bits|=2;}
        try{Task.FromCanceled(CancellationToken.None);}catch(ArgumentOutOfRangeException error){if(error.ParamName=="cancellationToken")bits|=4;}
        var source=new TaskCompletionSource<int>();source.SetCanceled(token);try{_=source.Task.Result;}catch(OperationCanceledException error){if(error.CancellationToken==token)bits|=8;}
        if(!source.TrySetCanceled(CancellationToken.None))bits|=16;
        var delay=Task.Delay(100,token);try{delay.GetAwaiter().GetResult();}catch(OperationCanceledException error){if(error.CancellationToken==token)bits|=32;}
        if(Task.Delay(TimeSpan.Zero).IsCompletedSuccessfully)bits|=64;
        try{Task.Delay(TimeSpan.FromDays(100));}catch(ArgumentOutOfRangeException error){if(error.ParamName=="delay")bits|=128;}
        return bits;
    }
}
