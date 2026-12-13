using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NilFramework.Scheduling;
namespace NilFramework.Samples.SystemCompletion;
public enum State:byte {Off=0,Реле=1}
public sealed class Node {public Node? Next;public byte[]? Payload;}
public static class Program
{
    public static int Main()
    {
        int checks=0;
        var leap=new DateTime(2024,2,29,12,34,56,DateTimeKind.Utc);
        if(leap.AddYears(1).Day==28 && leap.DayOfYear==60 && leap.Kind==DateTimeKind.Utc)checks|=1;
        if(TimeSpan.FromSeconds(1.25).Ticks==12500000 && (leap+TimeSpan.FromHours(1)-leap).TotalMinutes==60)checks|=2;
        string text="NilFramework: Реле \U0001f600";if(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text))==text)checks|=4;
        nint signed=-42;nuint maximum=nuint.MaxValue;
        if(signed.ToInt64()== -42 && unchecked((nint)maximum)== -1 && ((object)signed).GetType()==typeof(IntPtr))checks|=8;
        using(var cancel=new CancellationTokenSource()){
            int fired=0;using var registration=cancel.Token.Register(()=>fired++);
            var delay=Task.Delay(Timeout.Infinite,cancel.Token);cancel.Cancel();
            if(fired==1 && delay.IsCanceled)checks|=16;
            try{delay.GetAwaiter().GetResult();}catch(OperationCanceledException error){if(error.CancellationToken==cancel.Token)checks|=32;}
        }
        var source=new TaskCompletionSource<int>();var waiting=source.Task.WaitAsync(TimeSpan.FromSeconds(1));source.SetResult(42);
        for(int i=0;i<200 && !waiting.IsCompleted;i++)Scheduler.RunOnce(1);
        if(waiting.IsCompletedSuccessfully && waiting.Result==42 && Scheduler.PendingContinuations==0)checks|=64;
        if(Enum.TryParse(typeof(State),"рЕЛЕ",true,out object? value) && value!.GetType()==typeof(State) && (State)value==State.Реле)checks|=128;
        for(int i=0;i<64;i++){var node=new Node{Payload=new byte[128]};node.Next=node;if(node.Payload.Length!=128)return 0;}
        return checks;
    }
}
