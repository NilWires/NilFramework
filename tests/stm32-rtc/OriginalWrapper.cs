using System;using NilFramework.Diagnostics;using RTC=nanoFramework.Hardware.Stm32.RTC;
namespace Stm32RtcTests;
public static class OriginalWrapper {
 public static int Run(){DebugLog.Clear();bool boundary=false;try{global::Stm32.TestAlarms.Program.Main();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}if(!boundary)return 1;var alarm=RTC.GetAlarm();if(alarm.Year!=2026 || alarm.Month!=11 || alarm.Day!=29 || alarm.Hour!=23 || alarm.Minute!=30 || alarm.Second!=15)return 2;
#if DEBUG
  var chars=new char[512];int n=DebugLog.Read(chars,0,chars.Length);string text=new string(chars,0,n);if(!text.Contains("2018-10-29 23:30:15Z") || !text.Contains("2026-11-29 23:30:15Z"))return 3;
#endif
  GC.Collect();return 255;
 }
}
