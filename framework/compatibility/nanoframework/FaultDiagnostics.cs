using System;using System.Runtime.InteropServices;
namespace NilFramework.Diagnostics;
public enum FaultKind {ManagedException=1,NativeFault=2,Watchdog=3,Application=4}
public readonly struct FaultInfo {
 public FaultKind Kind{get;}public int Code{get;}public uint ProgramCounter{get;}public uint StackPointer{get;}public long TimestampTicks{get;}public uint Sequence{get;}
 internal FaultInfo(int kind,int code,uint pc,uint sp,long ticks,uint sequence){Kind=(FaultKind)kind;Code=code;ProgramCounter=pc;StackPointer=sp;TimestampTicks=ticks;Sequence=sequence;}
}
public static class FaultDiagnostics {
 public static bool TryGetLast(out FaultInfo fault){int e=Read(out int kind,out int code,out uint pc,out uint sp,out long ticks,out uint sequence);if(e<0)throw new InvalidOperationException("Fault record read failed.");fault=e==0?default:new FaultInfo(kind,code,pc,sp,ticks,sequence);return e!=0;}
 public static void RecordApplicationFault(int code){Note((int)FaultKind.Application,code,0,0,NilFramework.Scheduling.Scheduler.NowTicks);}
 public static void Clear()=>NativeClear();
 [DllImport("nilframework",EntryPoint="hex_fault_note",CallingConvention=CallingConvention.Cdecl)]static extern void Note(int kind,int code,uint pc,uint sp,long ticks);
 [DllImport("nilframework",EntryPoint="hex_fault_read",CallingConvention=CallingConvention.Cdecl)]static extern int Read(out int kind,out int code,out uint pc,out uint sp,out long ticks,out uint sequence);
 [DllImport("nilframework",EntryPoint="hex_fault_clear",CallingConvention=CallingConvention.Cdecl)]static extern void NativeClear();
}
