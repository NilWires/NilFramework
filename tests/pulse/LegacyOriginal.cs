using System;using System.Runtime.InteropServices;
namespace PulseTests;
public static partial class LegacyCases {
 [DllImport("nilframework",EntryPoint="pulse_legacy_boundary",CallingConvention=CallingConvention.Cdecl)]static extern int Boundary();
 public static int LegacyOriginal(){NilFramework.Diagnostics.DebugLog.Clear();try{ChangeCounter.Program.Main();return 1;}catch(InvalidOperationException){if(Boundary()!=1)return 2;}
#if DEBUG
 var chars=new char[512];int count=NilFramework.Diagnostics.DebugLog.Read(chars,0,chars.Length);string log=new string(chars,0,count);if(NilFramework.Diagnostics.DebugLog.DroppedCharacters!=0 || !log.Contains("Time:00:00:01") || !log.Contains("Count:2468") || !log.Contains("Count:1234") || !log.Contains("Period 0.001000 Sec | Frequency ") || log.Contains("System.TimeSpan"))return 3;
#endif
 NilFramework.Diagnostics.DebugLog.Clear();return 255;}
}
