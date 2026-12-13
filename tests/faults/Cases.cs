using System;using System.Runtime.InteropServices;using NilFramework.Diagnostics;
namespace FaultTests;
public static class Cases {
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="model_fault_corrupt")]static extern void Corrupt(int word);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="model_fault_native")]static extern void NativeFault();
 static void Check(bool b){if(!b)throw new InvalidOperationException("fault assertion");}
 public static int Record(){FaultDiagnostics.Clear();Check(!FaultDiagnostics.TryGetLast(out var f));FaultDiagnostics.RecordApplicationFault(-123);Check(FaultDiagnostics.TryGetLast(out f)&&f.Kind==FaultKind.Application&&f.Code==-123&&f.Sequence==1&&f.ProgramCounter==0&&f.StackPointer==0);FaultDiagnostics.RecordApplicationFault(77);Check(FaultDiagnostics.TryGetLast(out f)&&f.Code==77&&f.Sequence==2);FaultDiagnostics.Clear();return 255;}
 public static int Native(){FaultDiagnostics.Clear();NativeFault();Check(FaultDiagnostics.TryGetLast(out var f)&&f.Kind==FaultKind.NativeFault&&f.Code==unchecked((int)0xdeadbeef)&&f.ProgramCounter==0x10001235&&f.StackPointer==0x20080000&&f.TimestampTicks==1234567890123L);FaultDiagnostics.Clear();return 255;}
 public static int Corruption(){for(int i=0;i<10;i++){FaultDiagnostics.Clear();NativeFault();Corrupt(i);Check(!FaultDiagnostics.TryGetLast(out var f));}FaultDiagnostics.Clear();return 255;}
}
