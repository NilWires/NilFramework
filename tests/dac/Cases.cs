using System;using System.Device.Dac;using System.Runtime.InteropServices;
namespace DacTests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="dac_model_fault",CallingConvention=CallingConvention.Cdecl)]static extern void Fault(int n);
 [DllImport("nilframework",EntryPoint="dac_model_state",CallingConvention=CallingConvention.Cdecl)]static extern int State(int n);
 [DllImport("nilframework",EntryPoint="dac_model_pressure",CallingConvention=CallingConvention.Cdecl)]static extern void Pressure(int n);
 [DllImport("nilframework",EntryPoint="dac_model_unpressure",CallingConvention=CallingConvention.Cdecl)]static extern void Unpressure();
 public static int Lifecycle(){var controller=DacController.GetDefault();if(controller==null || controller.ChannelCount!=2 || controller.ResolutionInBits!=12 || DacController.GetDeviceSelector()!="DAC1")return 1;
  using(var ch=controller.OpenChannel(0)){if(ch.Controller!=controller)return 2;ch.WriteValue(0);ch.WriteValue(4095);try{ch.WriteValue(4096);return 3;}catch(ArgumentOutOfRangeException){}try{controller.OpenChannel(0);return 4;}catch(DacChannelAlreadyInUseException){}using var second=controller.OpenChannel(1);second.WriteValue(123);GC.Collect();}
  var disposed=controller.OpenChannel(0);disposed.Dispose();disposed.Dispose();try{disposed.WriteValue(1);return 5;}catch(ObjectDisposedException){}try{controller.OpenChannel(2);return 6;}catch(ArgumentOutOfRangeException){}return State(0)==0?255:7;
 }
 public static int Failures(){var c=DacController.GetDefault();Fault(1);try{c.OpenChannel(0);return 1;}catch(InvalidOperationException){}if(State(0)!=0)return 2;
  Fault(2);try{c.OpenChannel(0);return 3;}catch(InvalidOperationException){}if(State(0)!=0)return 4;
  Fault(3);try{c.OpenChannel(0);return 5;}catch(InvalidOperationException){}if(State(0)!=1)return 6;Fault(0);using(var retry=c.OpenChannel(0)){}
  var held=c.OpenChannel(0);Fault(4);try{held.Dispose();return 7;}catch(InvalidOperationException){}try{held.WriteValue(1);return 8;}catch(ObjectDisposedException){}
  try{c.OpenChannel(1);return 9;}catch(InvalidOperationException){}Fault(0);using(var next=c.OpenChannel(1)){held.Dispose();if(State(0)!=1)return 10;Fault(5);try{next.WriteValue(12);return 11;}catch(InvalidOperationException){}}
  return State(0)==0?255:12;
 }
 public static int Capacity(){var c=DacController.GetDefault();var all=new DacChannel[8];try{for(int i=0;i<8;i++)all[i]=c.OpenChannel(i);try{c.OpenChannel(8);return 1;}catch(InvalidOperationException){}if(State(0)!=8)return 2;}finally{for(int i=0;i<8;i++)if(all[i]!=null)all[i].Dispose();}return State(0)==0?255:3;}
 public static int Oom(){var c=DacController.GetDefault();Pressure(0);bool failed=false;try{c.OpenChannel(0);}catch(OutOfMemoryException){failed=true;}finally{Unpressure();}if(!failed || State(0)!=0)return 1;using(var ch=c.OpenChannel(0)){ch.WriteValue(1);}return State(0)==0?255:2;}
 public static int Unavailable()=>DacController.GetDefault()==null && DacController.GetDeviceSelector()==""?255:1;
}
