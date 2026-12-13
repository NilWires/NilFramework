using System;using System.Device.Gpio;using System.Runtime.InteropServices;
namespace PulseTests;
public static class Cases {
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="pulse_model_value")]static extern void Value(long count,long ticks);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="pulse_model_fault")]static extern void Fault(int code);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="pulse_model_state")]static extern int State(int field);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="pulse_model_pressure")]static extern void Pressure(int bytes);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="pulse_model_unpressure")]static extern void Unpressure();
 public static int Values(){using(var counter=new GpioPulseCounter(1,2)){
  if(counter.IsStarted || counter.Polarity!=GpioPulsePolarity.Falling || counter.FilterPulses!=0 || counter.Read().Count!=0)return 1;
  counter.Polarity=GpioPulsePolarity.Rising;counter.FilterPulses=20;counter.Start();if(!counter.IsStarted || State(1)!=2 || State(2)!=20)return 2;
  try{counter.Start();return 3;}catch(InvalidOperationException){}try{counter.Polarity=GpioPulsePolarity.Both;return 4;}catch(InvalidOperationException){}
  counter.FilterPulses=512;if(State(2)!=20)return 5;
  Value(long.MaxValue,1234567890123);var value=counter.Read();if(value.Count!=long.MaxValue || value.RelativeTime.Ticks!=1234567890123)return 6;GC.Collect();value=counter.Reset();if(value.Count!=long.MaxValue || counter.Read().Count!=0 || counter.Read().RelativeTime.Ticks!=1234567890123)return 7;
  Value(long.MinValue+1,1234567890124);if(counter.Read().Count!=long.MinValue+1)return 8;
  counter.Stop();if(counter.IsStarted || counter.Read().Count!=long.MinValue+1)return 9;try{counter.Stop();return 10;}catch(InvalidOperationException){}
  counter.Start();if(State(2)!=512)return 11;counter.Stop();try{counter.FilterPulses=1024;return 12;}catch(ArgumentException){}try{counter.Polarity=(GpioPulsePolarity)3;return 13;}catch(ArgumentOutOfRangeException){}
  try{using(var other=new GpioPulseCounter(2,3)){}return 14;}catch(InvalidOperationException){}
 }return State(0)==0?255:15;}
 public static int Failures(){Fault(1);try{using(var c=new GpioPulseCounter(1)){}return 1;}catch(InvalidOperationException){}if(State(0)!=0)return 2;
  Fault(2);try{using(var c=new GpioPulseCounter(1)){}return 3;}catch(InvalidOperationException){}if(State(0)!=0)return 4;
  Fault(3);try{using(var c=new GpioPulseCounter(1)){}return 5;}catch(InvalidOperationException){}if(State(0)!=1)return 6;Fault(0);using(var c=new GpioPulseCounter(1)){}
  var counter=new GpioPulseCounter(1);Fault(4);try{counter.Start();return 7;}catch(InvalidOperationException){}try{bool state=counter.IsStarted;return state?8:9;}catch(InvalidOperationException){}Fault(0);counter.Dispose();
  counter=new GpioPulseCounter(1);counter.Start();Fault(5);try{counter.Stop();return 10;}catch(InvalidOperationException){}try{counter.Read();return 11;}catch(InvalidOperationException){}Fault(0);counter.Dispose();
  counter=new GpioPulseCounter(1);counter.Start();Value(1234567890123,2345678901234);Fault(6);try{counter.Read();return 12;}catch(InvalidOperationException){}Fault(0);if(counter.Read().Count!=1234567890123)return 13;
  Fault(7);try{counter.Read();return 14;}catch(InvalidOperationException){}Fault(0);if(counter.Read().Count!=1234567890123)return 15;
  Fault(6);try{counter.Reset();return 16;}catch(InvalidOperationException){}Fault(0);try{counter.Read();return 17;}catch(InvalidOperationException){}counter.Dispose();
  counter=new GpioPulseCounter(1);Fault(8);try{counter.Dispose();return 18;}catch(InvalidOperationException){}Fault(0);using(var replacement=new GpioPulseCounter(1)){counter.Dispose();if(State(0)!=1)return 19;}try{counter.Read();return 20;}catch(ObjectDisposedException){}return 255;
 }
 public static int Capacity(){var counters=new GpioPulseCounter[8];try{for(int i=0;i<8;i++)counters[i]=new GpioPulseCounter(i*2,i*2+1);try{using(var extra=new GpioPulseCounter(40)){}return 1;}catch(InvalidOperationException){}if(State(0)!=8)return 2;}finally{for(int i=0;i<counters.Length;i++)if(counters[i]!=null)counters[i].Dispose();}try{using(var bad=new GpioPulseCounter(2,2)){}return 3;}catch(ArgumentException){}return State(0)==0?255:4;}
 public static int Oom(){using(var warm=new GpioPulseCounter(1)){}Pressure(0);bool failed=false;try{using(var c=new GpioPulseCounter(1)){} }catch(OutOfMemoryException){failed=true;}finally{Unpressure();}if(!failed || State(0)!=0)return 1;using(var retry=new GpioPulseCounter(1)){retry.Start();retry.Stop();}return 255;}
 public static int Unavailable(){try{using(var c=new GpioPulseCounter(1)){}return 1;}catch(NotSupportedException){return 255;}}
}
