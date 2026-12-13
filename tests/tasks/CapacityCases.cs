using System;
using System.Threading.Tasks;
using NilFramework.Scheduling;
namespace NilFramework.Tests.Tasks;
public static partial class Cases {
    private static int finals;
    private static async Task<int> Guarded(Task<int> input) {
        try {return await input;}
        finally {finals++;}
    }
    private static async Task<int> GuardedYield() {
        try {await Task.Yield();return 9;}
        finally {finals++;}
    }
    // Audit B1: an exhausted explicit continuation table must not make an await
    // bypass the user's finally/using blocks or fault the suspended method.
    public static int ContinuationCapacityFinally() {
        effects=0;finals=0;var gate=new TaskCompletionSource<int>();
        for(int i=0;i<64;i++)gate.Task.GetAwaiter().OnCompleted(Increment);
        try{Scheduler.Post(Increment);return 1;}catch(InvalidOperationException){}
        var probe=new TaskCompletionSource<int>();var task=Guarded(probe.Task);var yielded=GuardedYield();
        if(task.IsCompleted || yielded.IsCompleted)return finals==2 ? 2 : 3; // 3: finally was lost.
        if(finals!=0)return 4;
        probe.SetResult(7);gate.SetResult(0);
        for(int i=0;i<200 && (Scheduler.PendingContinuations!=0 || !task.IsCompleted || !yielded.IsCompleted);i++)Scheduler.RunOnce(1);
        if(!task.IsCompletedSuccessfully || task.Result!=7 || !yielded.IsCompletedSuccessfully || yielded.Result!=9)return 5;
        if(finals!=2 || effects!=64 || Scheduler.PendingContinuations!=0 || Scheduler.ReadyContinuations!=0)return 6;
        return 255;
    }
    // Exact overflow order: a full explicit table, then suspended async methods
    // raise the pending count above 64, then one more explicit registration.
    // It must be refused; it must never search past the end of the table.
    public static int ContinuationCapacityFullThenAsync() {
        effects=0;finals=0;var gate=new TaskCompletionSource<int>();var probe=new TaskCompletionSource<int>();
        for(int i=0;i<64;i++)gate.Task.GetAwaiter().OnCompleted(Increment);
        var first=Guarded(probe.Task);var second=Guarded(probe.Task);var yielded=GuardedYield();
        if(first.IsCompleted || second.IsCompleted || yielded.IsCompleted || Scheduler.PendingContinuations!=67)return 1;
        for(int attempt=0;attempt<3;attempt++) {
            try{Scheduler.Post(Increment);return 2;}catch(InvalidOperationException){}
            try{probe.Task.GetAwaiter().OnCompleted(Increment);return 3;}catch(InvalidOperationException){}
        }
        if(Scheduler.PendingContinuations!=67 || effects!=0 || finals!=0)return 4;
        probe.SetResult(5);gate.SetResult(0);
        for(int i=0;i<300 && Scheduler.PendingContinuations!=0;i++)Scheduler.RunOnce(1);
        if(first.Result!=5 || second.Result!=5 || yielded.Result!=9 || finals!=3 || effects!=64)return 5;
        for(int i=0;i<64;i++)Scheduler.Post(Increment);
        try{Scheduler.Post(Increment);return 6;}catch(InvalidOperationException){}
        for(int i=0;i<300 && Scheduler.PendingContinuations!=0;i++)Scheduler.RunOnce(1);
        return effects==128 && Scheduler.ReadyContinuations==0 ? 255 : 7;
    }
    // Owned async continuations and explicit registrations are counted apart:
    // suspended methods neither consume nor overflow the 64-entry table.
    public static int ContinuationCapacityMixed() {
        effects=0;finals=0;var gate=new TaskCompletionSource<int>();var probe=new TaskCompletionSource<int>();
        var first=Guarded(probe.Task);var second=Guarded(probe.Task);
        if(Scheduler.PendingContinuations!=2)return 1;
        // Suspended methods must not shrink the explicit table...
        try{for(int i=0;i<64;i++)gate.Task.GetAwaiter().OnCompleted(Increment);}catch(InvalidOperationException){return 2;}
        if(Scheduler.PendingContinuations!=66)return 3;
        // ...and one more explicit registration fails cleanly instead of running past it.
        try{Scheduler.Post(Increment);return 4;}catch(InvalidOperationException){}
        try{gate.Task.GetAwaiter().OnCompleted(Increment);return 5;}catch(InvalidOperationException){}
        var third=Guarded(probe.Task);
        if(third.IsCompleted || Scheduler.PendingContinuations!=67)return 6;
        probe.SetResult(3);gate.SetResult(0);
        for(int i=0;i<300 && Scheduler.PendingContinuations!=0;i++)Scheduler.RunOnce(1);
        if(first.Result!=3 || second.Result!=3 || third.Result!=3 || finals!=3 || effects!=64)return 7;
        if(Scheduler.PendingContinuations!=0 || Scheduler.ReadyContinuations!=0)return 8;
        Scheduler.Post(Increment);Scheduler.RunOnce(1);
        return effects==65 && Scheduler.PendingContinuations==0 ? 255 : 9;
    }
}
