using System;using System.Device.Gpio;using System.Device.I2c;using System.Runtime.InteropServices;using nanoFramework.Hardware.Esp32;
namespace I2cSlaveTests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="slave_model_schedule",CallingConvention=CallingConvention.Cdecl)]static extern void Schedule(int value,int polls);
 [DllImport("nilframework",EntryPoint="slave_model_inject",CallingConvention=CallingConvention.Cdecl)]static extern void Inject(int first,int count);
 [DllImport("nilframework",EntryPoint="slave_model_fault",CallingConvention=CallingConvention.Cdecl)]static extern void Fault(int id);
 [DllImport("nilframework",EntryPoint="slave_model_tx_count",CallingConvention=CallingConvention.Cdecl)]static extern int Count();
 [DllImport("nilframework",EntryPoint="slave_model_tx_byte",CallingConvention=CallingConvention.Cdecl)]static extern int Byte(int n);
 static void Setup(){Configuration.SetPinFunction(Gpio.IO18,DeviceFunction.I2C1_DATA);Configuration.SetPinFunction(Gpio.IO19,DeviceFunction.I2C1_CLOCK);}
 public static int Api(){Setup();int f=0;using var slave=new I2cSlaveDevice(1,0x10);Schedule(0x22,2);GC.Collect();if(slave.BusId==1&&slave.DeviceAddress==0x10&&slave.ReadByte(out byte command,20)&&command==0x22)f|=1;
  if(slave.Write(new byte[]{0xbe,0xef},10)==2&&Count()==2&&Byte(0)==0xbe&&Byte(1)==0xef&&slave.WriteByte(3,int.MaxValue)&&slave.WriteByte(4))f|=2;
  Inject(0x41,3);GC.Collect();byte[] data={9,9,9,9,9,9};if(slave.Read(new SpanByte(data,1,4),3)==3&&data[0]==9&&data[1]==0x41&&data[3]==0x43&&data[4]==9&&data[5]==9)f|=4;
  if(!slave.ReadByte(out byte missing,0)&&missing==0)f|=8;
  using(var gpio=new GpioController())try{gpio.OpenPin(18,PinMode.Output);}catch(InvalidOperationException){f|=16;}
  try{using var master=new I2cDevice(new I2cConnectionSettings(1,0x10));}catch(InvalidOperationException){f|=32;}
  try{Configuration.SetPinFunction(20,DeviceFunction.I2C1_DATA);}catch(InvalidOperationException){f|=64;}
  slave.Dispose();slave.Dispose();using(var next=new I2cSlaveDevice(1,0x10)){Inject(7,1);if(next.ReadByte(out byte value,0)&&value==7)f|=128;}return f;
 }
 public static int Failures(){Setup();int f=0;Fault(1);try{using var failed=new I2cSlaveDevice(1,0x10);}catch(InvalidOperationException){f|=1;}
  Fault(2);Fault(3);try{using var failed=new I2cSlaveDevice(1,0x10);}catch(InvalidOperationException){using var gpio=new GpioController();try{gpio.OpenPin(18,PinMode.Output);}catch(InvalidOperationException){f|=2;}}
  using var slave=new I2cSlaveDevice(1,0x10);Fault(3);try{slave.Dispose();}catch(InvalidOperationException){f|=4;}
  Fault(4);if(!slave.WriteByte(1,0))f|=8;Fault(5);if(slave.Write(new byte[]{1,2},0)==1)f|=16;
  Fault(6);try{slave.WriteByte(2,0);}catch(InvalidOperationException){f|=32;}
  Inject(0,300);try{slave.ReadByte(out byte value,0);}catch(InvalidOperationException){Inject(0x22,1);if(slave.ReadByte(out byte recovered,0)&&recovered==0x22)f|=64;}
  try{slave.ReadByte(out byte value,-2);}catch(ArgumentOutOfRangeException){f|=128;}return f;
 }
 public static int Unavailable(){Setup();try{using var slave=new I2cSlaveDevice(1,0x10);return 1;}catch(NotSupportedException){using var gpio=new GpioController();using var pin=gpio.OpenPin(18,PinMode.Output);pin.Write(PinValue.High);return 255;}}
}
