using System;
namespace NilFramework.Devices;

public enum DeviceOperationState { Pending=0, Completed=1, Failed=2, Cancelled=3 }

// Explicit polling extension. Optional framework/async adds Task-based wrappers.
// Dispose every operation. Do not modify its buffers until it becomes terminal.
public sealed partial class DeviceOperation : IDisposable
{
    internal readonly object Owner;
    private int ticket=-1;
    internal int Ticket {get {Validate();return ticket;}}
    public DeviceOperationState State { get; private set; }
    public int NativeResult { get; private set; }
    public int Transferred { get; private set; }
    public bool IsCompleted => State!=DeviceOperationState.Pending;
    internal DeviceOperation(object owner) { Owner=owner; }
    internal DeviceOperation Attach(int value)
    {
        Check(value); ticket=value; return this;
    }
    private static void Check(int value) { if (value<0) throw new InvalidOperationException("Async adapter failed."); }
    private void Validate() { if (ticket<0) throw new InvalidOperationException("Operation is disposed."); }
    public bool Poll()
    {
        Validate(); int state=0,result=0,count=0;
        Check(NativePoll(ticket,ref state,ref result,ref count));
        State=(DeviceOperationState)state; NativeResult=result; Transferred=count;
        return IsCompleted;
    }
    public void Cancel() { Validate(); Check(NativeCancel(ticket)); Poll(); }
    public void Dispose()
    {
        if (ticket<0) return;
        Check(NativeCancel(ticket)); Check(NativeRelease(ticket)); ticket=-1;
    }

}
