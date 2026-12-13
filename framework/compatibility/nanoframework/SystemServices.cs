using System;
using System.Runtime.InteropServices;
using NilFramework.Scheduling;
namespace NilFramework.Hardware {
 [Flags] public enum SystemCapabilities {None=0,Clock=1,Watchdog=2,Reboot=4}
 [Flags] public enum ResetReason {Unknown=0,PowerOn=1,External=2,Software=4,Watchdog=8,Brownout=16,Fault=32,DeepSleep=64}
 public enum WatchdogState {Disabled=0,Enabled=1,Indeterminate=2}
 public static class SystemServices {
  public static SystemCapabilities Capabilities {get{int n=Native.Capabilities();Native.Check(n);return (SystemCapabilities)n;}}
  public static ResetReason ResetReason {get{int n=Native.Reason();Native.Check(n);return (ResetReason)n;}}
 }
 public static class SystemClock {
  public static bool TrySynchronize(){int e=Native.ClockGet(out long ticks);if(e==-6||e==-8)return false;Native.Check(e);Scheduler.SetUtcNow(new DateTime(ticks,DateTimeKind.Utc));return true;}
 }
 public static class Watchdog {
  public static WatchdogState State {get{int n=Native.WatchdogState();Native.Check(n);return (WatchdogState)n;}}
  public static void Configure(TimeSpan timeout,bool pauseOnDebug=false){long t=timeout.Ticks;if(t<=0||t%TimeSpan.TicksPerMillisecond!=0||t/TimeSpan.TicksPerMillisecond>int.MaxValue)throw new ArgumentOutOfRangeException("timeout");Native.Check(Native.WatchdogStart((int)(t/TimeSpan.TicksPerMillisecond),pauseOnDebug?1:0));}
  public static void Feed()=>Native.Check(Native.WatchdogFeed());
 }
 internal static class Native {
  internal static void Check(int e){if(e==-6)throw new NotSupportedException("Platform system service is unavailable.");if(e<0)throw new InvalidOperationException("Platform system service failed.");}
  [DllImport("nilframework",EntryPoint="hex_system_capabilities",CallingConvention=CallingConvention.Cdecl)]internal static extern int Capabilities();
  [DllImport("nilframework",EntryPoint="hex_system_clock_get",CallingConvention=CallingConvention.Cdecl)]internal static extern int ClockGet(out long ticks);
  [DllImport("nilframework",EntryPoint="hex_system_clock_set",CallingConvention=CallingConvention.Cdecl)]internal static extern int ClockSet(long ticks);
  [DllImport("nilframework",EntryPoint="hex_system_watchdog_start",CallingConvention=CallingConvention.Cdecl)]internal static extern int WatchdogStart(int ms,int pause);
  [DllImport("nilframework",EntryPoint="hex_system_watchdog_feed",CallingConvention=CallingConvention.Cdecl)]internal static extern int WatchdogFeed();
  [DllImport("nilframework",EntryPoint="hex_system_watchdog_state",CallingConvention=CallingConvention.Cdecl)]internal static extern int WatchdogState();
  [DllImport("nilframework",EntryPoint="hex_system_reset_reason",CallingConvention=CallingConvention.Cdecl)]internal static extern int Reason();
  [DllImport("nilframework",EntryPoint="hex_system_reboot",CallingConvention=CallingConvention.Cdecl)]internal static extern int Reboot();
 }
}
namespace nanoFramework.Runtime.Native {
 public static class Rtc {
  public static bool SetSystemTime(DateTime time){if(time.Kind==DateTimeKind.Local)throw new ArgumentException("Use UTC or an unspecified UTC calendar value.","time");int e=NilFramework.Hardware.Native.ClockSet(time.Ticks);if(e==-6||e==-8)return false;NilFramework.Hardware.Native.Check(e);Scheduler.SetUtcNow(new DateTime(time.Ticks,DateTimeKind.Utc));return true;}
 }
 public enum RebootOption {NormalReboot=0,EnterNanoBooter=1,ClrOnly=2,EnterProprietaryBooter=8}
 public delegate void RebootEventHandler();
 public class Power {
  private static bool rebooting;
  public static event RebootEventHandler? OnRebootEvent;
  public static void RebootDevice(RebootOption rebootOption=RebootOption.NormalReboot)=>RebootDevice(-1,rebootOption);
  public static void RebootDevice(int exeConstraintTimeout,RebootOption rebootOption=RebootOption.NormalReboot){
   if(exeConstraintTimeout< -1)throw new ArgumentOutOfRangeException("exeConstraintTimeout");
   if(exeConstraintTimeout!=-1||rebootOption!=RebootOption.NormalReboot)throw new NotSupportedException("Only a normal reboot with cooperative handlers is supported.");
   if((NilFramework.Hardware.SystemServices.Capabilities&NilFramework.Hardware.SystemCapabilities.Reboot)==0)throw new NotSupportedException();
   if(rebooting)throw new InvalidOperationException("Reboot cannot be reentered.");
   rebooting=true;try{var handlers=OnRebootEvent;handlers?.Invoke();NilFramework.Hardware.Native.Check(NilFramework.Hardware.Native.Reboot());throw new InvalidOperationException("Reboot returned unexpectedly.");}finally{rebooting=false;}
  }
 }
}
