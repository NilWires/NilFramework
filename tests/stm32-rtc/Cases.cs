using System;using System.Runtime.InteropServices;using RTC=nanoFramework.Hardware.Stm32.RTC;
namespace Stm32RtcTests;
public static class Cases {
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="rtc_model_calendar")]static extern void Calendar(int year,int month,int day);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="rtc_model_fault")]static extern void Fault(int value);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="rtc_model_alarm_bits")]static extern uint Bits();
 public static int Projection(){Calendar(2026,11,19);RTC.SetAlarm(new DateTime(2018,10,29,23,30,15));var alarm=RTC.GetAlarm();if(alarm.Year!=2026 || alarm.Month!=11 || alarm.Day!=29 || alarm.Hour!=23 || alarm.Minute!=30 || alarm.Second!=15 || alarm.Kind!=DateTimeKind.Unspecified)return 1;
  if(Bits()!=0x29233015u)return 2;
  Calendar(2026,12,30);RTC.SetAlarm(new DateTime(2000,1,2,1,2,3));alarm=RTC.GetAlarm();if(alarm.Year!=2027 || alarm.Month!=1 || alarm.Day!=2 || alarm.Hour!=1)return 3;
  Calendar(2024,2,28);RTC.SetAlarm(new DateTime(2024,2,29,0,0,0));alarm=RTC.GetAlarm();if(alarm.Month!=2 || alarm.Day!=29)return 4;
  Calendar(2026,2,28);try{RTC.GetAlarm();return 5;}catch(InvalidOperationException){}
  Calendar(2026,11,19);RTC.SetAlarm(new DateTime(2026,11,19,1,2,3));if(RTC.GetAlarm().Day!=19)return 6;GC.Collect();return 255;
 }
 public static int Failures(){Calendar(2026,11,19);Fault(1);try{RTC.SetAlarm(new DateTime(2026,11,20));return 1;}catch(InvalidOperationException){}Fault(0);RTC.SetAlarm(new DateTime(2026,11,20));
  Fault(2);try{RTC.SetAlarm(new DateTime(2026,11,21));return 2;}catch(InvalidOperationException){}Fault(0);RTC.SetAlarm(new DateTime(2026,11,21));
  Fault(3);try{RTC.GetAlarm();return 3;}catch(NotSupportedException){}Fault(0);RTC.SetAlarm(new DateTime(2026,11,21));
  Calendar(2026,2,30);try{RTC.GetAlarm();return 4;}catch(InvalidOperationException){}Calendar(2026,11,19);if(RTC.GetAlarm().Day!=21)return 5;return 255;
 }
 public static int Unavailable(){try{RTC.SetAlarm(new DateTime(2026,11,20));return 1;}catch(NotSupportedException){}try{RTC.GetAlarm();return 2;}catch(NotSupportedException){return 255;}}
}
