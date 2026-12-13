using System;
using System.Threading;
using System.Threading.Tasks;
using System.Device.Spi;
using System.Device.I2c;
using NilFramework.Scheduling;
namespace NilFramework.Tests.Tasks;
public static partial class Cases {
    [System.Runtime.InteropServices.DllImport("nilframework",CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl,EntryPoint="task_model_pressure")]private static extern void Pressure(int budget);
    [System.Runtime.InteropServices.DllImport("nilframework",CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl,EntryPoint="task_model_unpressure")]private static extern void Unpressure();
    public static int JoinsOom() {
        int oom=0,succeeded=0;
        for(int budget=0;budget<=4096;budget+=256) {
            var a=new TaskCompletionSource<int>();var b=new TaskCompletionSource<int>();var inputs=new Task[]{a.Task,b.Task};
            Task<Task>? race=null;Pressure(budget);
            try{race=Task.WhenAny(inputs);succeeded++;}catch(OutOfMemoryException){oom++;}
            finally{Unpressure();}
            if(race==null){if(Scheduler.PendingContinuations!=0)return 1;}
            else{a.SetResult(1);Scheduler.RunOnce();if(race.Result!=a.Task || Scheduler.PendingContinuations!=0)return 2;}
        }
        var first=new InvalidOperationException("oom-first");var second=new ArgumentException("oom-second");
        var x=new TaskCompletionSource<int>();var y=new TaskCompletionSource<int>();var all=Task.WhenAll(x.Task,y.Task);
        x.SetException(first);Scheduler.RunOnce();Pressure(0);
        y.SetException(second);Scheduler.RunOnce();Unpressure();
        if(!all.IsFaulted || Scheduler.PendingContinuations!=0 || oom==0 || succeeded==0)return 3;
        try{all.GetAwaiter().GetResult();return 4;}catch(OutOfMemoryException){}
        return 255;
    }
    public static int JoinsAll() {
        var a=new TaskCompletionSource<int>();var b=new TaskCompletionSource<int>();
        var inputs=new Task<int>[]{b.Task,a.Task,b.Task};var joined=Task.WhenAll(inputs);inputs[0]=Task.FromResult(-1);
        a.SetResult(10);Scheduler.RunOnce();if(joined.IsCompleted)return 1;
        b.SetResult(20);if(joined.IsCompleted)return 2;Scheduler.RunOnce();
        var result=joined.Result;if(result.Length!=3 || result[0]!=20 || result[1]!=10 || result[2]!=20)return 3;
        if(!Task.WhenAll(new Task[0]).IsCompletedSuccessfully || Task.WhenAll<int>(new Task<int>[0]).Result.Length!=0)return 4;
        if(Task.WhenAll(Task.FromResult(1),Task.FromResult(2)).Result[1]!=2)return 5;
        return Scheduler.PendingContinuations==0 ? 255 : 6;
    }
    private struct JoinValue {public string Name;public long Code;}
    public static int JoinsValues() {
        var a=new TaskCompletionSource<JoinValue>();var b=new TaskCompletionSource<JoinValue>();
        var all=Task.WhenAll(a.Task,b.Task);
        string text="value-"+41.ToString();b.SetResult(new JoinValue{Name=text,Code=0x123456789abcL});
        Collect();Scheduler.RunOnce();if(all.IsCompleted)return 1;
        a.SetResult(new JoinValue{Name="first",Code=1});Scheduler.RunOnce();Collect();
        if(all.Result[1].Name!="value-41" || all.Result[1].Code!=0x123456789abcL || all.Result[0].Code!=1)return 2;
        var winner=new TaskCompletionSource<string>();var loser=new TaskCompletionSource<string>();
        var inputs=new Task<string>[]{loser.Task,winner.Task};var race=Task.WhenAny(inputs);inputs[1]=loser.Task;
        winner.SetResult(text);Collect();Scheduler.RunOnce();
        if(race.Result!=winner.Task || race.Result.Result!="value-41" || loser.Task.IsCompleted)return 3;
        var strings=Task.WhenAll(Task.FromResult<string?>(null),Task.FromResult<string?>(text));Collect();
        if(strings.Result[0]!=null || strings.Result[1]!="value-41")return 4;
        return Scheduler.PendingContinuations==0 ? 255 : 5;
    }
    public static int JoinsAny() {
        var never=new TaskCompletionSource<int>();
        for(int i=0;i<16;i++) {
            var source=new TaskCompletionSource<int>();var race=Task.WhenAny(never.Task,source.Task,source.Task);
            source.SetResult(i);Scheduler.RunOnce(1);
            if(!race.IsCompletedSuccessfully || race.Result!=source.Task || race.Result.Result!=i || never.Task.IsCompleted)return 1;
            if(Scheduler.PendingContinuations!=0 || Scheduler.ReadyContinuations!=0)return 2;
        }
        var a=new TaskCompletionSource<int>();var b=new TaskCompletionSource<int>();
        var both=Task.WhenAny(new Task[]{a.Task,b.Task});b.SetResult(2);a.SetResult(1);Scheduler.RunOnce(1);
        if(both.Result!=b.Task || Scheduler.PendingContinuations!=0)return 3;
        var error=new InvalidOperationException("winner");var failed=Task.FromException<int>(error);
        var faultRace=Task.WhenAny(never.Task,failed);
        if(!faultRace.IsCompletedSuccessfully || faultRace.Result!=failed)return 4;
        try{faultRace.Result.GetAwaiter().GetResult();return 5;}catch(InvalidOperationException e){if(e!=error)return 6;}
        var canceled=new TaskCompletionSource<int>();var cancelRace=Task.WhenAny(never.Task,canceled.Task);canceled.SetCanceled();Scheduler.RunOnce();
        if(!cancelRace.IsCompletedSuccessfully || !cancelRace.Result.IsCanceled || never.Task.IsCompleted)return 7;
        var snapshot=new Task[]{never.Task,failed};var instant=Task.WhenAny(snapshot);snapshot[1]=never.Task;
        if(instant.Result!=failed)return 8;
        return Scheduler.PendingContinuations==0 ? 255 : 9;
    }
    public static int JoinsFaults() {
        var a=new TaskCompletionSource<int>();var b=new TaskCompletionSource<int>();var c=new TaskCompletionSource<int>();
        var first=new InvalidOperationException("first");var second=new ArgumentException("second");
        var all=Task.WhenAll(a.Task,b.Task,c.Task);b.SetCanceled();a.SetException(first);Scheduler.RunOnce();
        if(all.IsCompleted)return 1;c.SetException(second);Scheduler.RunOnce();
        if(!all.IsFaulted || all.Exception!.InnerExceptions.Count!=2 || all.Exception.InnerExceptions[0]!=first || all.Exception.InnerExceptions[1]!=second)return 2;
        try{all.GetAwaiter().GetResult();return 3;}catch(InvalidOperationException e){if(e!=first)return 4;}
        Task nested=Task.WhenAll(new Task[]{all,Task.FromException(second)});
        if(!nested.IsFaulted || nested.Exception!.InnerExceptions.Count!=3 || nested.Exception.InnerExceptions[1]!=second)return 5;
        var copy=new Exception[]{first,second};var aggregate=new AggregateException(copy);copy[0]=second;
        if(aggregate.InnerException!=first || aggregate.InnerExceptions[0]!=first)return 6;
        var cancellation=Task.WhenAll(new Task[]{b.Task,Task.CompletedTask});
        if(!cancellation.IsCanceled || cancellation.Exception!=null)return 7;
        try{cancellation.GetAwaiter().GetResult();return 8;}catch(OperationCanceledException){}
        return Scheduler.PendingContinuations==0 ? 255 : 9;
    }
    public static int JoinsCapacity() {
        var a=new TaskCompletionSource<int>();var b=new TaskCompletionSource<int>();
        for(int i=0;i<63;i++)Scheduler.Post(Increment);
        try{Task.WhenAll(a.Task,b.Task);return 1;}catch(InvalidOperationException){}
        if(Scheduler.PendingContinuations!=63 || Scheduler.ReadyContinuations!=63)return 2;
        try{Task.WhenAny(a.Task,b.Task);return 3;}catch(InvalidOperationException){}
        if(Scheduler.PendingContinuations!=63)return 4;Scheduler.RunOnce(64);
        var race=Task.WhenAny(a.Task,b.Task);a.SetResult(10);Scheduler.RunOnce(1);
        if(race.Result!=a.Task || Scheduler.PendingContinuations!=0)return 5;
        // A loser's ordinary continuation must remain attached after race cleanup.
        b.Task.GetAwaiter().OnCompleted(Increment);var next=Task.WhenAny(a.Task,b.Task);
        if(next.Result!=a.Task || Scheduler.PendingContinuations!=1)return 6;
        b.SetResult(20);Scheduler.RunOnce();
        effects=0;var winner=new TaskCompletionSource<int>();var loser=new TaskCompletionSource<int>();
        loser.Task.GetAwaiter().OnCompleted(Increment);var middle=Task.WhenAny(winner.Task,loser.Task);loser.Task.GetAwaiter().OnCompleted(Increment);
        winner.SetResult(1);Scheduler.RunOnce(1);
        if(middle.Result!=winner.Task || Scheduler.PendingContinuations!=2 || effects!=0)return 14;
        loser.SetResult(2);Scheduler.RunOnce();if(effects!=2 || Scheduler.PendingContinuations!=0)return 15;
        try{Task.WhenAll((Task[])null!);return 7;}catch(ArgumentNullException){}
        try{Task.WhenAny(new Task[0]);return 8;}catch(ArgumentException){}
        try{Task.WhenAll(new Task[]{a.Task,null!});return 9;}catch(ArgumentException){}
        try{Task.WhenAny<int>((Task<int>[])null!);return 10;}catch(ArgumentNullException){}
        try{Task.WhenAny<int>(new Task<int>[0]);return 11;}catch(ArgumentException){}
        try{Task.WhenAny(new Task<int>[]{a.Task,null!});return 12;}catch(ArgumentException){}
        return Scheduler.PendingContinuations==0 ? 255 : 13;
    }
    private static async Task<int> JoinDeviceRun() {
        using var spi=SpiDevice.Create(new SpiConnectionSettings(0));using var i2c=I2cDevice.Create(new I2cConnectionSettings(0,0x48));
        byte[] tx=new byte[16],rx=new byte[16],reading=new byte[3];tx[0]=93;
        Task s=spi.TransferFullDuplexAsync(new SpanByte(tx),new SpanByte(rx),100);
        Task<I2cTransferResult> i=i2c.ReadAsync(new SpanByte(reading),100);
        if(Channels()!=4)return 1;Collect();
        Task winner=await Task.WhenAny(s,i);
        if(winner!=s && winner!=i)return 2;
        await Task.WhenAll(s,i);
        if(!s.IsCompletedSuccessfully || !i.IsCompletedSuccessfully || rx[0]!=93 || reading[2]!=0x42 || i.Result.BytesTransferred!=3)return 3;
        return Channels()==0 && Handles()==0 && Scheduler.PendingContinuations==0 ? 255 : 4;
    }
    public static int JoinDevices(){var task=JoinDeviceRun();for(int i=0;i<500 && !task.IsCompleted;i++)Scheduler.RunOnce(1);return task.Result;}
    private static async Task<int> JoinCancelRun() {
        using var spi=SpiDevice.Create(new SpiConnectionSettings(0));using var i2c=I2cDevice.Create(new I2cConnectionSettings(0,0x48));
        byte[] buffer=new byte[16],read=new byte[16];using var cancel=new CancellationTokenSource();
        Pause(1);Task s=spi.WriteAsync(new SpanByte(buffer),100,cancel.Token);Task i=i2c.ReadAsync(new SpanByte(read),100);
        Task all=Task.WhenAll(s,i);var race=Task.WhenAny(s,i);cancel.Cancel();
        Task winner=await race;if(winner!=s || !winner.IsCanceled || all.IsCompleted || i.IsCompleted || Channels()!=2)return 1;
        Pause(0);try{await all;return 2;}catch(OperationCanceledException){}
        if(!all.IsCanceled || !i.IsCompletedSuccessfully || Handles()!=0 || Channels()!=0)return 3;
        await Task.WhenAll(spi.WriteAsync(new SpanByte(buffer),100),i2c.ReadAsync(new SpanByte(read),100));
        return Handles()==0 && Channels()==0 ? 255 : 4;
    }
    public static int JoinDeviceCancel(){var task=JoinCancelRun();for(int i=0;i<500 && !task.IsCompleted;i++)Scheduler.RunOnce(1);return task.Result;}
    private static async Task<int> JoinErrorRun() {
        using var spi=SpiDevice.Create(new SpiConnectionSettings(0));using var i2c=I2cDevice.Create(new I2cConnectionSettings(0,0x48));
        byte[] buffer=new byte[16],read=new byte[16];using var cancel=new CancellationTokenSource();
        Pause(1);Task s=spi.WriteAsync(new SpanByte(buffer),100);Task i=i2c.ReadAsync(new SpanByte(read),100,cancel.Token);
        Task all=Task.WhenAll(s,i);var race=Task.WhenAny(s,i);cancel.Cancel();
        Task winner=await race;if(!race.IsCompletedSuccessfully || winner!=i || !i.IsCanceled || all.IsCompleted)return 1;
        InjectError(); // Only SPI still owns DMA channels; preserve the I2C cancellation.
        try{await all;return 2;}catch(InvalidOperationException){}
        if(!all.IsFaulted || !s.IsFaulted || !i.IsCanceled || all.Exception!.InnerExceptions.Count!=1 || Handles()!=0 || Channels()!=0)return 3;
        Pause(0);await Task.WhenAll(spi.WriteAsync(new SpanByte(buffer),100),i2c.ReadAsync(new SpanByte(read),100));
        return Handles()==0 && Channels()==0 ? 255 : 4;
    }
    public static int JoinDeviceErrors(){var task=JoinErrorRun();for(int i=0;i<500 && !task.IsCompleted;i++)Scheduler.RunOnce(1);return task.Result;}
    private static async Task<int> JoinDoubleFaultRun() {
        using var spi=SpiDevice.Create(new SpiConnectionSettings(0));using var i2c=I2cDevice.Create(new I2cConnectionSettings(0,0x48));
        byte[] buffer=new byte[16],read=new byte[16];
        Pause(1);Task spiFault=spi.WriteAsync(new SpanByte(buffer),100);Task i2cFault=i2c.ReadAsync(new SpanByte(read),100);
        Task bothFault=Task.WhenAll(spiFault,i2cFault);var firstFault=Task.WhenAny(spiFault,i2cFault);InjectError();
        Task failedWinner=await firstFault;if(!firstFault.IsCompletedSuccessfully || !failedWinner.IsFaulted)return 5;
        try{await bothFault;return 6;}catch(InvalidOperationException){}
        if(!bothFault.IsFaulted || bothFault.Exception!.InnerExceptions.Count!=2 || Handles()!=0 || Channels()!=0)return 7;
        if(bothFault.Exception.InnerExceptions[0]!=spiFault.Exception!.InnerException || bothFault.Exception.InnerExceptions[1]!=i2cFault.Exception!.InnerException)return 8;
        Pause(0);await Task.WhenAll(spi.WriteAsync(new SpanByte(buffer),100),i2c.ReadAsync(new SpanByte(read),100));
        return Handles()==0 && Channels()==0 ? 255 : 9;
    }
    public static int JoinDeviceFaults(){var task=JoinDoubleFaultRun();for(int i=0;i<500 && !task.IsCompleted;i++)Scheduler.RunOnce(1);return task.Result;}
}
