using System;using System.Runtime.InteropServices;
namespace PulseTests;
public static class OriginalWrapper {
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="pulse_original_prepare")]static extern int Prepare();
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="pulse_original_finish")]static extern int Finish();
 public static int Run(){if(Prepare()!=0)return 1;bool boundary=false;try{global::TestEsp32Counter.Program.Main();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}if(!boundary)return 2;if(Finish()!=0)return 3;GC.Collect();return 255;}
}
