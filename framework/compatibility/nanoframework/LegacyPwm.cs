using System;using System.Runtime.InteropServices;
namespace Windows.Devices.Pwm;
public enum PwmPulsePolarity {ActiveHigh=0,ActiveLow=1}
internal static class LegacyPwmNative {
 internal static int Check(int status){if(status==-6)throw new NotSupportedException("PWM capability is outside this adapter profile.");if(status<0)throw new InvalidOperationException("PWM controller operation failed.");return status;}
 [DllImport("nilframework",EntryPoint="hex_pwm_controller_info",CallingConvention=CallingConvention.Cdecl)]internal static extern int Info(int index,int field);
 [DllImport("nilframework",EntryPoint="hex_pwm_controller_prepare",CallingConvention=CallingConvention.Cdecl)]internal static extern int Prepare(int chip,int frequency);
 [DllImport("nilframework",EntryPoint="hex_pwm_controller_open",CallingConvention=CallingConvention.Cdecl)]internal static extern int Open(int chip,int pin,int frequency,int duty,out int actual);
 [DllImport("nilframework",EntryPoint="hex_pwm_duty",CallingConvention=CallingConvention.Cdecl)]internal static extern int Duty(int token,int duty);
 [DllImport("nilframework",EntryPoint="hex_pwm_run",CallingConvention=CallingConvention.Cdecl)]internal static extern int Run(int token,int running);
 [DllImport("nilframework",EntryPoint="hex_pwm_close",CallingConvention=CallingConvention.Cdecl)]internal static extern int Close(int token);
}
public sealed class PwmController {
#if NILFRAMEWORK_STM32
 private const string Prefix="TIM";
#else
 private const string Prefix="PWM";
#endif
 private static PwmController[] controllers;private readonly int index,chip;private int requested,actual,opened;
 private PwmController(int index,int chip){this.index=index;this.chip=chip;}
 private void Alive(){if(LegacyPwmNative.Check(LegacyPwmNative.Info(index,0))!=chip)throw new InvalidOperationException("PWM routing changed.");}
 private static PwmController At(int index){int chip=LegacyPwmNative.Info(index,0);if(chip==-13)return null;LegacyPwmNative.Check(chip);if(controllers==null)controllers=new PwmController[32];var value=controllers[index];if(value==null || value.chip!=chip)controllers[index]=value=new PwmController(index,chip);return value;}
 public static PwmController GetDefault()=>At(0);
 public static string GetDeviceSelector(){string result="";for(int i=0;i<32;i++){var value=At(i);if(value==null)break;result+=(i==0?"":",")+Prefix+value.chip.ToString();}return result;}
 public static PwmController FromId(string deviceId){if(deviceId==null)throw new ArgumentNullException(nameof(deviceId));for(int i=0;i<32;i++){var value=At(i);if(value==null)break;if(deviceId==Prefix+value.chip.ToString())return value;}throw new ArgumentException("No configured PWM controller has this ID.");}
 public int PinCount {get{Alive();return LegacyPwmNative.Check(LegacyPwmNative.Info(index,1));}}
 public double ActualFrequency=>actual;
 public double MinFrequency=>throw new NotSupportedException("Universal PWM frequency limits are not exposed by this BSP.");
 public double MaxFrequency=>throw new NotSupportedException("Universal PWM frequency limits are not exposed by this BSP.");
 public double SetDesiredFrequency(double desiredFrequency){Alive();if(!(desiredFrequency>=1 && desiredFrequency<=int.MaxValue))throw new ArgumentOutOfRangeException(nameof(desiredFrequency));int frequency=(int)desiredFrequency;if(opened!=0 && frequency!=requested)throw new InvalidOperationException("Close the controller's PWM pins before changing frequency.");int result=LegacyPwmNative.Check(LegacyPwmNative.Prepare(chip,frequency));if(result==0)throw new InvalidOperationException("Invalid actual frequency.");requested=frequency;actual=result;return actual;}
 public PwmPin OpenPin(int pinNumber){Alive();if(requested==0)throw new InvalidOperationException("Set the desired frequency before opening a PWM pin.");if(pinNumber<0)throw new ArgumentOutOfRangeException(nameof(pinNumber));var pin=new PwmPin(this);int token=LegacyPwmNative.Check(LegacyPwmNative.Open(chip,pinNumber,requested,0,out int frequency));if(token==0)throw new InvalidOperationException("Invalid PWM handle.");pin.Attach(token);opened++;actual=frequency;return pin;}
 internal void Released(){opened--;}
}
public sealed class PwmPin:IDisposable {
 private int token;private bool running;private double duty;private readonly PwmController controller;
 internal PwmPin(PwmController controller){this.controller=controller;}internal void Attach(int value){token=value;}
 private void Alive(){if(token==0)throw new ObjectDisposedException(nameof(PwmPin));}
 public PwmController Controller=>controller;public bool IsStarted {get{Alive();return running;}}
 public PwmPulsePolarity Polarity {get{Alive();return PwmPulsePolarity.ActiveHigh;}set{Alive();if((uint)value>1)throw new ArgumentOutOfRangeException(nameof(value));if(value!=PwmPulsePolarity.ActiveHigh)throw new NotSupportedException("Active-low PWM requires a native polarity and stopped-level contract.");}}
 public double GetActiveDutyCyclePercentage(){Alive();return duty;}
 public void SetActiveDutyCyclePercentage(double dutyCyclePercentage){Alive();if(!(dutyCyclePercentage>=0 && dutyCyclePercentage<=1))throw new ArgumentOutOfRangeException(nameof(dutyCyclePercentage));LegacyPwmNative.Check(LegacyPwmNative.Duty(token,(int)(dutyCyclePercentage*10000)));duty=dutyCyclePercentage;}
 public void Start(){Alive();LegacyPwmNative.Check(LegacyPwmNative.Run(token,1));running=true;}
 public void Stop(){Alive();LegacyPwmNative.Check(LegacyPwmNative.Run(token,0));running=false;}
 public void Dispose(){if(token==0)return;LegacyPwmNative.Check(LegacyPwmNative.Close(token));token=0;running=false;controller.Released();}
}
