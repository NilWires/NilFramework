using System;using System.Collections;using System.Runtime.InteropServices;using nanoFramework.Device.OneWire;
namespace OneWireTests;
public static class Cases {
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="ow_model_mode")]static extern void Mode(int mode);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="ow_model_fault")]static extern void Fault(int fault);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="ow_model_state")]static extern int State();
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="ow_model_pressure")]static extern void Pressure(int budget);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="ow_model_unpressure")]static extern void Unpressure();
 public static int Discovery(){
  Mode(4);using(var host=new OneWireHost()){
   try{using(var duplicate=new OneWireHost()){}return 1;}catch(InvalidOperationException){}
   if(!host.TouchReset() || host.WriteByte(0x33)!=1)return 2;
   for(int i=0;i<8;i++){byte value=host.ReadByte();if(i==0 && value!=0x28)return 3;}
   var all=host.FindAllDevices();if(all.Count!=4)return 4;
   for(int i=0;i<all.Count;i++){var rom=(byte[])all[i];if(rom.Length!=8 || rom[0]!=0x28)return 5;for(int j=0;j<i;j++){var other=(byte[])all[j];bool same=true;for(int b=0;b<8;b++)if(rom[b]!=other[b])same=false;if(same)return 6;}}
   byte saved=((byte[])all[0])[1];host.SerialNumber[1]=99;if(((byte[])all[0])[1]!=saved)return 7;
   int alarms=0;for(bool found=host.FindFirstDevice(true,true);found;found=host.FindNextDevice(true,true))alarms++;if(alarms!=2)return 8;
   int noReset=0;for(bool found=host.FindFirstDevice(true,false);found;found=host.FindNextDevice(false,false))noReset++;if(noReset!=4)return 18;
   if(!host.FindFirstDevice(true,false))return 9;var first=host.SerialNumber;host.SerialNumber=new byte[8];if(ReferenceEquals(first,host.SerialNumber))return 10;
   if(!host.FindFirstDevice(true,false))return 11;
   try{host.SerialNumber=null;return 12;}catch(ArgumentNullException){}try{host.SerialNumber=new byte[7];return 13;}catch(ArgumentException){}
   GC.Collect();if(host.FindAllDevices().Count!=4)return 14;
  }if(State()!=0)return 15;Mode(0);using(var empty=new OneWireHost()){if(empty.TouchReset() || empty.FindFirstDevice(true,false) || empty.FindAllDevices().Count!=0)return 16;}Mode(1);using(var one=new OneWireHost()){if(!one.FindFirstDevice(true,false) || one.FindNextDevice(false,false))return 17;}return 255;
 }
 public static int Failures(){
  Mode(1);Fault(1);try{using(var bad=new OneWireHost()){}return 1;}catch(InvalidOperationException){}if(State()!=0)return 2;
  Fault(2);try{using(var bad=new OneWireHost()){}return 3;}catch(InvalidOperationException){}if(State()!=0)return 4;
  Fault(3);try{using(var bad=new OneWireHost()){}return 5;}catch(InvalidOperationException){}if(State()!=1)return 6;
  Fault(0);var host=new OneWireHost();if(State()!=1)return 7;
  Fault(4);try{host.TouchReset();return 8;}catch(InvalidOperationException){}
  Fault(5);try{host.TouchBit(true);return 9;}catch(InvalidOperationException){}
  Fault(6);try{host.TouchByte(0);return 10;}catch(InvalidOperationException){}
  Fault(0);if(!host.FindFirstDevice(true,false))return 11;
  Fault(8);try{host.FindFirstDevice(true,false);return 18;}catch(InvalidOperationException){}Fault(0);if(!host.FindFirstDevice(true,false))return 19;
  Fault(7);try{host.Dispose();return 12;}catch(InvalidOperationException){}try{host.TouchReset();return 13;}catch(InvalidOperationException){}
  Fault(0);using(var recovered=new OneWireHost()){host.Dispose();host.Dispose();if(State()!=1 || !recovered.TouchReset())return 14;}if(State()!=0)return 15;try{host.ReadByte();return 16;}catch(ObjectDisposedException){}
  Mode(5);using(var invalidCrc=new OneWireHost()){if(invalidCrc.FindFirstDevice(true,false))return 17;}return 255;
 }
 public static int Oom(){Mode(1);using(var warm=new OneWireHost()){}Pressure(0);bool failed=false;try{using(var host=new OneWireHost()){} }catch(OutOfMemoryException){failed=true;}finally{Unpressure();}if(!failed || State()!=0)return 1;using(var retry=new OneWireHost()){if(!retry.TouchReset())return 2;}return 255;}
 public static int Unavailable(){try{using(var host=new OneWireHost()){}return 1;}catch(NotSupportedException){return 255;}}
}
