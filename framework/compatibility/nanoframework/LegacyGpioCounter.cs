using System;using System.Runtime.InteropServices;
namespace Windows.Devices.Gpio;
public enum GpioChangePolarity {Both=0,Falling=1,Rising=2}
public struct GpioChangeCount {public ulong Count;public TimeSpan RelativeTime;}
public sealed class GpioChangeCounter:IDisposable {
 private readonly GpioPin pin;private int token;private GpioChangePolarity polarity=GpioChangePolarity.Falling;
 public GpioChangeCounter(GpioPin pin){this.pin=pin??throw new ArgumentNullException(nameof(pin));Action recovery=RecoverPartial;pin.AcquireCounter();try{token=Check(Open(pin.PinNumber));if(token==0)throw new InvalidOperationException("Invalid counter handle.");}catch{pin.CounterFailed(recovery);throw;}}
 private static int Check(int status){if(status==-6)throw new NotSupportedException("Borrowed-input pulse-counter capability is not installed.");if(status<0)throw new InvalidOperationException("GPIO counter operation failed.");return status;}
 private void Alive(){if(token==0)throw new ObjectDisposedException(nameof(GpioChangeCounter));}
 private void RecoverPartial(){Check(Recover(pin.PinNumber));}
 public bool IsStarted {get{Alive();return Check(State(token))!=0;}}
 public GpioChangePolarity Polarity {get{Alive();return polarity;}set{Alive();if((uint)value>2)throw new ArgumentOutOfRangeException(nameof(value));if(IsStarted)throw new InvalidOperationException("Stop the counter before changing polarity.");polarity=value;}}
 public void Start(){Alive();Check(StartNative(token,(int)polarity,0));}
 public void Stop(){Alive();Check(StopNative(token));}
 public GpioChangeCount Read()=>Snapshot(false);public GpioChangeCount Reset()=>Snapshot(true);
 private GpioChangeCount Snapshot(bool reset){Alive();Check(ReadNative(token,reset?1:0,out long count,out long ticks));return new GpioChangeCount{Count=unchecked((ulong)count),RelativeTime=new TimeSpan(ticks)};}
 public void Dispose(){if(token==0)return;Check(Close(token));token=0;pin.CounterReleased();}
 [DllImport("nilframework",EntryPoint="hex_pulse_open_gpio",CallingConvention=CallingConvention.Cdecl)]static extern int Open(int pin);
 [DllImport("nilframework",EntryPoint="hex_pulse_gpio_recover",CallingConvention=CallingConvention.Cdecl)]static extern int Recover(int pin);
 [DllImport("nilframework",EntryPoint="hex_pulse_state",CallingConvention=CallingConvention.Cdecl)]static extern int State(int token);
 [DllImport("nilframework",EntryPoint="hex_pulse_start",CallingConvention=CallingConvention.Cdecl)]static extern int StartNative(int token,int polarity,int filter);
 [DllImport("nilframework",EntryPoint="hex_pulse_stop",CallingConvention=CallingConvention.Cdecl)]static extern int StopNative(int token);
 [DllImport("nilframework",EntryPoint="hex_pulse_read",CallingConvention=CallingConvention.Cdecl)]static extern int ReadNative(int token,int reset,out long count,out long ticks);
 [DllImport("nilframework",EntryPoint="hex_pulse_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int token);
}
