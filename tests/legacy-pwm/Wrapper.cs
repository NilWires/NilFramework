using System;using System.Runtime.InteropServices;
namespace LegacyPwmSample;
public static class Wrapper {
 [DllImport("nilframework",EntryPoint="legacy_pwm_boundary",CallingConvention=CallingConvention.Cdecl)]static extern int Boundary();
 public static int Run(){try{PwmTest.Program.Main();return 1;}catch(InvalidOperationException){return Boundary()==1?255:2;}}
}
