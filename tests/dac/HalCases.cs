using System;using System.Device.Dac;using System.Runtime.InteropServices;
namespace DacHalTests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="dac_hal_state",CallingConvention=CallingConvention.Cdecl)]static extern int State(int field);
 [DllImport("nilframework",EntryPoint="dac_hal_other",CallingConvention=CallingConvention.Cdecl)]static extern int Other(int action);
 public static int Registers(){var c=DacController.GetDefault();using(var first=c.OpenChannel(0)){first.WriteValue(1234);if(State(0)!=1 || State(1)!=1234 || State(4)!=1)return 1;using(var second=c.OpenChannel(1)){second.WriteValue(4095);if(State(0)!=3 || State(2)!=4095 || State(3)!=15)return 2;GC.Collect();}if(State(0)!=1 || State(5)!=0 || State(3)!=3)return 3;try{first.WriteValue(4096);return 4;}catch(ArgumentOutOfRangeException){}if(State(1)!=1234)return 5;}return State(0)==0 && State(4)==0 && State(3)==0?255:6;}
 public static int PinLeases(){var c=DacController.GetDefault();if(Other(6)!=0)return 7;try{c.OpenChannel(0);return 8;}catch(DacChannelAlreadyInUseException){}if(Other(2)!=-3 || Other(7)!=0)return 9;if(Other(0)!=0)return 1;try{c.OpenChannel(0);return 2;}catch(DacChannelAlreadyInUseException){}Other(1);using(var ch=c.OpenChannel(0)){Other(1);if(Other(0)!=-3 || Other(2)!=-3 || State(4)!=1)return 3;}if(Other(2)!=0)return 4;try{c.OpenChannel(0);return 5;}catch(InvalidOperationException){}if(Other(3)!=0)return 6;using(var retry=c.OpenChannel(0)){}return 255;}
 public static int PartialOpen(){var c=DacController.GetDefault();Other(4);try{c.OpenChannel(0);return 1;}catch(DacChannelAlreadyInUseException){}if(State(4)!=0 || State(0)!=0)return 2;Other(5);using(var retry=c.OpenChannel(0)){retry.WriteValue(2345);if(State(1)!=2345)return 3;}return 255;}
}
