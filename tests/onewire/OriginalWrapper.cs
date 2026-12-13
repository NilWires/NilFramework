using System;using System.Runtime.InteropServices;using NilFramework.Diagnostics;
namespace OneWireTests;
public static class OriginalWrapper {
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="ow_original_prepare")]static extern void Prepare();
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="ow_original_finish")]static extern int Finish();
 public static int Run(){Prepare();DebugLog.Clear();bool boundary=false;try{OneWire.TestApp.Program.Main();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}
  if(!boundary)return 1;
#if DEBUG
  var chars=new char[512];int n=DebugLog.Read(chars,0,chars.Length);var text=new string(chars,0,n);if(!text.Contains("Device present") || !text.Contains("device found:") || !text.Contains("1 devices found"))return 2;
#endif
  if(Finish()!=0)return 3;GC.Collect();return 255;
 }
}
