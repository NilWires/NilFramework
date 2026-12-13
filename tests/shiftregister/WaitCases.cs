using System;
using System.Threading;
namespace ShiftTests;
public static class WaitCases
{
    static void Check(bool value){if(!value)throw new InvalidOperationException("Cancellation wait contract");}
    public static int Run()
    {
        Check(!CancellationToken.None.WaitHandle.WaitOne(0));
        Check(!new CancellationToken(false).WaitHandle.WaitOne(1));
        Check(new CancellationToken(true).WaitHandle.WaitOne(0));
        using(var source=new CancellationTokenSource())
        {
            var token=source.Token;var handle=token.WaitHandle;
            Check(handle==source.Token.WaitHandle && !handle.WaitOne(0));
            source.Cancel();Check(handle.WaitOne() && handle.WaitOne(0));
        }
        using(var source=new CancellationTokenSource())
        {
            source.CancelAfter(3);Check(source.Token.WaitHandle.WaitOne(100));
        }
        var disposed=new CancellationTokenSource();var old=disposed.Token;var oldHandle=old.WaitHandle;
        disposed.Dispose();disposed.Dispose();
        try{_ = old.WaitHandle;Check(false);}catch(ObjectDisposedException){}
        try{oldHandle.WaitOne(0);Check(false);}catch(ObjectDisposedException){}
        using(var source=new CancellationTokenSource())
        {
            try{source.Token.WaitHandle.WaitOne(-2);Check(false);}catch(ArgumentOutOfRangeException){}
            var registration=source.Token.Register(()=>throw new InvalidOperationException("callback"));
            try{source.Cancel();Check(false);}catch(AggregateException){}
            Check(source.Token.WaitHandle.WaitOne(0));registration.Dispose();
        }
#if SHIFTREGISTER_MODEL
        using(var source=new CancellationTokenSource())
        {
            bool tested=false;
            NilFramework.Scheduling.Scheduler.Post(()=>{
                Check(!source.Token.WaitHandle.WaitOne(0));
                try{source.Token.WaitHandle.WaitOne(1);}catch(InvalidOperationException){tested=true;}
            });
            NilFramework.Scheduling.Scheduler.RunOnce();Check(tested);
            try{source.Token.WaitHandle.WaitOne(0,true);Check(false);}catch(NotSupportedException){}
        }
#endif
        GC.Collect();return 255;
    }
}
