using System;
using System.Runtime.InteropServices;
namespace System.Device.Pwm;
public enum PwmPulsePolarity { ActiveHigh=0, ActiveLow=1 }
public sealed class PwmChannel : IDisposable {
    private int handle,frequency,duty;
    public PwmChannel(int chip,int channel,int frequency=400,double dutyCyclePercentage=0.5) { if(chip<0)throw new ArgumentOutOfRangeException("chip");if(channel<0)throw new ArgumentOutOfRangeException("channel");Initialize(chip,channel,-1,frequency,dutyCyclePercentage); }
    private PwmChannel(int pin,int frequency,double dutyCyclePercentage) { Initialize(-1,-1,pin,frequency,dutyCyclePercentage); }
    public static PwmChannel Create(int chip,int channel,int frequency=400,double dutyCyclePercentage=0.5)=>new PwmChannel(chip,channel,frequency,dutyCyclePercentage);
    public static PwmChannel CreateFromPin(int pin,int frequency=400,double dutyCyclePercentage=0.5) { if(pin<0)throw new ArgumentOutOfRangeException("pin");return new PwmChannel(pin,frequency,dutyCyclePercentage); }
    private static int Duty(double value,string parameter){if(!(value>=0 && value<=1))throw new ArgumentOutOfRangeException(parameter);return (int)(value*10000);}
    private void Initialize(int chip,int channel,int pin,int requested,double value){
        if(requested<=0)throw new ArgumentOutOfRangeException("frequency");int scaled=Duty(value,"dutyCyclePercentage");
        int token=Open(chip,channel,pin,requested,scaled,out int actual);Check(token);handle=token;frequency=actual;duty=scaled;
    }
    private void Validate(){if(handle==0)throw new InvalidOperationException("PWM channel is disposed.");}
    private static void Check(int status){if(status<0)throw new InvalidOperationException("PWM adapter failed.");}
    public int Frequency { get{Validate();return frequency;}set{Validate();if(value<=0)throw new ArgumentOutOfRangeException("value");int actual=SetFrequency(handle,value);Check(actual);frequency=actual;} }
    public double DutyCycle { get{Validate();return duty/10000.0;}set{Validate();int scaled=Duty(value,"value");Check(SetDuty(handle,scaled));duty=scaled;} }
    public void Start(){Validate();Check(Run(handle,1));}
    public void Stop(){Validate();Check(Run(handle,0));}
    public void Dispose(){if(handle==0)return;Check(Close(handle));handle=0;}
    [DllImport("nilframework",EntryPoint="hex_pwm_open",CallingConvention=CallingConvention.Cdecl)] private static extern int Open(int chip,int channel,int pin,int frequency,int duty,out int actual);
    [DllImport("nilframework",EntryPoint="hex_pwm_frequency",CallingConvention=CallingConvention.Cdecl)] private static extern int SetFrequency(int handle,int frequency);
    [DllImport("nilframework",EntryPoint="hex_pwm_duty",CallingConvention=CallingConvention.Cdecl)] private static extern int SetDuty(int handle,int duty);
    [DllImport("nilframework",EntryPoint="hex_pwm_run",CallingConvention=CallingConvention.Cdecl)] private static extern int Run(int handle,int running);
    [DllImport("nilframework",EntryPoint="hex_pwm_close",CallingConvention=CallingConvention.Cdecl)] private static extern int Close(int handle);
}
