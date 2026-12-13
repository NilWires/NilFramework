using System;using System.Device.I2c;using System.Runtime.InteropServices;using System.Threading;
using Iot.Device.Am2320;using nanoFramework.Hardware.Esp32;
namespace Am2320Tests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="model_am_fault",CallingConvention=CallingConvention.Cdecl)]static extern void Fault(int value);
 [DllImport("nilframework",EntryPoint="model_am_reads",CallingConvention=CallingConvention.Cdecl)]static extern int Reads();
 static Am2320 Open(){Configuration.SetPinFunction(21,DeviceFunction.I2C1_DATA);Configuration.SetPinFunction(22,DeviceFunction.I2C1_CLOCK);return new Am2320(new I2cDevice(new I2cConnectionSettings(1,0x5c)));}
 public static int ReadRetry(string[] ignored){using var sensor=Open();int f=0;
  if(Math.Abs(sensor.Temperature.DegreesCelsius-23.4)<0.000001)f|=1;
  if(sensor.Humidity.Percent==50)f|=2;if(sensor.IsLastReadSuccessful)f|=4;if(Reads()==1)f|=8;
  GC.Collect();var info=sensor.DeviceInformation;if(info!=null&&info.Model==0x2320&&info.Version==7&&info.DeviceId==0x12345678)f|=16;
  Thread.Sleep(1500);Fault(1);var temperature=sensor.Temperature;if(!sensor.IsLastReadSuccessful&&temperature.Equals(default(UnitsNet.Temperature)))f|=32;
  var humidity=sensor.Humidity;if(Reads()==2&&!sensor.IsLastReadSuccessful)f|=64;
  Thread.Sleep(1500);if(Math.Abs(sensor.Temperature.DegreesCelsius-23.4)<0.000001&&sensor.IsLastReadSuccessful&&Reads()==3)f|=128;
  return f;
 }
 public static int InformationErrors(string[] ignored){using var sensor=Open();Fault(1);if(sensor.DeviceInformation!=null)return 1;Fault(2);if(sensor.DeviceInformation!=null)return 2;var value=sensor.DeviceInformation;return value!=null&&value.DeviceId==0x12345678?255:3;}
 // An upstream source behavior, not an endorsed temperature result. AM2320
 // sign/magnitude 0x800F should mean -1.5C; the pinned driver uses signed Int16.
 public static int UpstreamNegative(string[] ignored){using var sensor=Open();Fault(3);double value=sensor.Temperature.DegreesCelsius;return sensor.IsLastReadSuccessful&&Math.Abs(value-(-3275.3))<0.000001?255:1;}
}
