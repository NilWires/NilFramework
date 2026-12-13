using System;using System.Runtime.InteropServices;using nanoFramework.Hardware.Esp32;
namespace SleepTests;
public static class Cases {
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="sleep_model_status")]static extern void Status(int value);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="sleep_model_time")]static extern ulong Time();
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="sleep_model_calls")]static extern int Calls();
 public static int Timers(){Status(0);int before=Calls();if(Sleep.EnableWakeupByTimer(new TimeSpan(-1))!=EspNativeError.INVALID_ARG || Calls()!=before)return 1;
  if(Sleep.EnableWakeupByTimer(new TimeSpan(0))!=EspNativeError.OK || Time()!=0)return 2;
  if(Sleep.EnableWakeupByTimer(new TimeSpan(19))!=EspNativeError.OK || Time()!=1)return 3;
  if(Sleep.EnableWakeupByTimer(new TimeSpan(0,0,10))!=EspNativeError.OK || Time()!=10000000UL)return 4;
  if(Sleep.EnableWakeupByTimer(new TimeSpan(long.MaxValue))!=EspNativeError.OK || Time()!=922337203685477580UL)return 5;
  Status(0x102);if(Sleep.EnableWakeupByTimer(new TimeSpan(100))!=EspNativeError.INVALID_ARG)return 6;Status(-1);if(Sleep.EnableWakeupByTimer(new TimeSpan(100))!=EspNativeError.FAIL)return 7;Status(0);return 255;
 }
 public static int Causes(){for(int i=0;i<=14;i++){if(i==1)continue;Status(i);if((int)Sleep.GetWakeupCause()!=i)return 1;}Status(-1);try{Sleep.GetWakeupCause();return 2;}catch(InvalidOperationException){}Status(0);return 255;}
 public static int Light(){Status(0);if(Sleep.StartLightSleep()!=EspNativeError.OK)return 1;Status(0x107);if(Sleep.StartLightSleep()!=EspNativeError.TIMEOUT)return 2;Status(0x103);if(Sleep.StartLightSleep()!=EspNativeError.INVALID_STATE)return 3;Status(-1);if(Sleep.StartLightSleep()!=EspNativeError.FAIL)return 4;Status(0);return 255;}
 public static int UnexpectedDeepReturn(){try{Sleep.StartDeepSleep();return 1;}catch(InvalidOperationException e){return e.Message=="Deep sleep returned unexpectedly."?255:2;}}
 public static int DeepBoundary(){if(Sleep.EnableWakeupByTimer(new TimeSpan(0,0,10))!=EspNativeError.OK)return 1;Sleep.StartDeepSleep();return 2;}
}
