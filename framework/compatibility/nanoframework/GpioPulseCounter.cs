using System;using System.Runtime.InteropServices;
namespace System.Device.Gpio;
public enum GpioPulsePolarity {Both=0,Falling=1,Rising=2}
public struct GpioPulseCount {public long Count;public TimeSpan RelativeTime;}
public sealed class GpioPulseCounter : IDisposable {
 private int handle;private GpioPulsePolarity polarity=GpioPulsePolarity.Falling;private ushort filter;
 public GpioPulseCounter(int pinNumberA,int pinNumberB=-1){if(pinNumberA<0 || pinNumberA>255 || pinNumberB< -1 || pinNumberB>255 || pinNumberA==pinNumberB)throw new ArgumentException("Invalid counter pins.");handle=Check(Open(pinNumberA,pinNumberB));if(handle==0)throw new InvalidOperationException("Invalid counter handle.");}
 private static int Check(int status){if(status==-6)throw new NotSupportedException("Pulse-counter BSP capability is not installed.");if(status<0)throw new InvalidOperationException("Pulse-counter operation failed: "+status.ToString());return status;}
 private void Alive(){if(handle==0)throw new ObjectDisposedException(nameof(GpioPulseCounter));}
 public bool IsStarted {get{Alive();return Check(State(handle))!=0;}}
 public GpioPulsePolarity Polarity {get{Alive();return polarity;}set{Alive();if((uint)value>2)throw new ArgumentOutOfRangeException(nameof(value));if(IsStarted)throw new InvalidOperationException("Stop counting before changing polarity.");polarity=value;}}
 // As in nanoFramework, the requested filter is applied on the next Start.
 public ushort FilterPulses {get{Alive();return filter;}set{Alive();if(value>1023)throw new ArgumentException("Filter must fit ten bits.");filter=value;}}
 public void Start(){Alive();Check(StartNative(handle,(int)polarity,filter));}
 public void Stop(){Alive();Check(StopNative(handle));}
 public GpioPulseCount Read()=>Snapshot(false);
 public GpioPulseCount Reset()=>Snapshot(true);
 private GpioPulseCount Snapshot(bool reset){Alive();Check(ReadNative(handle,reset?1:0,out long count,out long ticks));return new GpioPulseCount{Count=count,RelativeTime=new TimeSpan(ticks)};}
 public void Dispose(){if(handle==0)return;Check(Close(handle));handle=0;}
 [DllImport("nilframework",EntryPoint="hex_pulse_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open(int a,int b);
 [DllImport("nilframework",EntryPoint="hex_pulse_state",CallingConvention=CallingConvention.Cdecl)]static extern int State(int token);
 [DllImport("nilframework",EntryPoint="hex_pulse_start",CallingConvention=CallingConvention.Cdecl)]static extern int StartNative(int token,int polarity,int filter);
 [DllImport("nilframework",EntryPoint="hex_pulse_stop",CallingConvention=CallingConvention.Cdecl)]static extern int StopNative(int token);
 [DllImport("nilframework",EntryPoint="hex_pulse_read",CallingConvention=CallingConvention.Cdecl)]static extern int ReadNative(int token,int reset,out long count,out long ticks);
 [DllImport("nilframework",EntryPoint="hex_pulse_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int token);
}
