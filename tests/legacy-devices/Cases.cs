using System;using System.Runtime.InteropServices;using NilFramework.Scheduling;using G=Windows.Devices.Gpio;using I=Windows.Devices.I2c;using S=Windows.Devices.Spi;
namespace LegacyDeviceTests;
public static class Cases {
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="legacy_model_fault")]static extern void Fault(int value);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="legacy_model_edge")]static extern void Edge(int pin,int value);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="legacy_model_spi_info")]static extern int Info(int field);
 private static G.GpioPin expectedSender;private static int edges;private static G.GpioPinEdge last;
 private static void Changed(object sender,G.GpioPinValueChangedEventArgs e){if(!ReferenceEquals(sender,expectedSender))throw new InvalidOperationException("Legacy sender mismatch.");edges++;last=e.Edge;}
 public static int Gpio(){var controller=G.GpioController.GetDefault();if(!ReferenceEquals(controller,G.GpioController.GetDefault()) || controller.PinCount!=40)return 1;
  using(var output=controller.OpenPin(2)){output.SetDriveMode(G.GpioPinDriveMode.Output);output.Write(G.GpioPinValue.High);if(output.Read()!=G.GpioPinValue.High || output.GetDriveMode()!=G.GpioPinDriveMode.Output)return 2;output.Toggle();if(output.Read()!=G.GpioPinValue.Low)return 3;
   if(controller.TryOpenPin(2,G.GpioSharingMode.Exclusive,out var duplicate,out var status) || duplicate!=null || status!=G.GpioOpenStatus.SharingViolation)return 4;}
  if(controller.TryOpenPin(99,G.GpioSharingMode.Exclusive,out var absent,out var why) || absent!=null || why!=G.GpioOpenStatus.PinUnavailable)return 5;
  using(var input=controller.OpenPin(3)){expectedSender=input;edges=0;input.SetDriveMode(G.GpioPinDriveMode.InputPullUp);input.DebounceTimeout=TimeSpan.Zero;input.ValueChanged+=Changed;GC.Collect();Edge(3,1);Scheduler.RunOnce();if(edges!=1 || last!=G.GpioPinEdge.RisingEdge)return 6;Edge(3,0);Scheduler.RunOnce();if(edges!=2 || last!=G.GpioPinEdge.FallingEdge)return 7;input.ValueChanged-=Changed;Edge(3,1);Scheduler.RunOnce();if(edges!=2)return 8;expectedSender=null;}
  try{controller.OpenPin(2,G.GpioSharingMode.SharedReadOnly);return 9;}catch(NotSupportedException){}return 255;
 }
 public static int I2c(){var settings=new I.I2cConnectionSettings(0x40){SharingMode=I.I2cSharingMode.Shared,BusSpeed=I.I2cBusSpeed.FastMode};var first=I.I2cDevice.FromId("I2C1",settings);var second=I.I2cDevice.FromId("I2C1",settings);settings.SlaveAddress=0x41;if(first.ConnectionSettings.SlaveAddress!=0x40 || first.DeviceId!="I2C1")return 1;
  try{using(var bad=I.I2cDevice.FromId("I2C1",new I.I2cConnectionSettings(0x40){BusSpeed=I.I2cBusSpeed.FastMode})){}return 2;}catch(I.I2cDeviceAlreadyInUseException){}
  var bytes=new byte[3];first.Read(bytes);if(bytes[0]!=0x40 || bytes[2]!=0x42)return 3;first.Dispose();first.Dispose();var result=second.WriteReadPartial(new byte[]{7},bytes);if(result.BytesTransferred!=4 || result.Status!=I.I2cTransferStatus.FullTransfer)return 4;
  Fault(0x108);result=second.ReadPartial(bytes);if(result.Status!=I.I2cTransferStatus.SlaveAddressNotAcknowledged || result.BytesTransferred!=0)return 5;Fault(0x107);if(second.ReadPartial(bytes).Status!=I.I2cTransferStatus.ClockStretchTimeout)return 6;
  Fault(0x108);try{second.Read(bytes);return 7;}catch(InvalidOperationException){}second.Dispose();try{second.Read(bytes);return 8;}catch(ObjectDisposedException){}
  using(var exclusive=I.I2cDevice.FromId("I2C1",new I.I2cConnectionSettings(0x40){BusSpeed=I.I2cBusSpeed.FastMode})){exclusive.Write(new byte[]{1});}
  try{I.I2cDevice.FromId("I2C0",settings);return 9;}catch(ArgumentOutOfRangeException){}return 255;
 }
 public static int Spi(){var settings=new S.SpiConnectionSettings(7){SharingMode=S.SpiSharingMode.Shared};var first=S.SpiDevice.FromId("SPI1",settings);var second=S.SpiDevice.FromId("SPI1",settings);settings.ClockFrequency=123;if(first.ConnectionSettings.ClockFrequency!=1000000)return 1;
  try{using(var bad=S.SpiDevice.FromId("SPI1",new S.SpiConnectionSettings(7))){}return 2;}catch(S.SpiDeviceAlreadyInUseException){}
  byte[] write={0xA5,0x5A},read=new byte[3];int before=Info(0);first.TransferSequential(write,read);if(Info(0)!=before+1 || Info(1)!=40 || Info(2)!=0xA5 || read[0]!=0 || read[2]!=0 || write[0]!=0xA5)return 3;
  first.Dispose();byte[] echo=new byte[2];second.TransferFullDuplex(write,echo);if(echo[0]!=0xA5 || echo[1]!=0x5A)return 4;second.Dispose();
  using(var words=S.SpiDevice.FromId("SPI1",new S.SpiConnectionSettings(7){DataBitLength=16})){var wordsRead=new ushort[2];before=Info(0);words.TransferSequential(new ushort[]{0x1234},wordsRead);if(Info(0)!=before+1 || Info(1)!=48 || Info(2)!=0x12 || wordsRead[0]!=0 || wordsRead[1]!=0)return 5;}
  return 255;
 }
 public static int Cleanup(){var i=I.I2cDevice.FromId("I2C1",new I.I2cConnectionSettings(0x40){BusSpeed=I.I2cBusSpeed.FastMode,SharingMode=I.I2cSharingMode.Shared});Fault(-1);try{i.Dispose();return 1;}catch(InvalidOperationException){}try{i.Write(new byte[]{1});return 2;}catch(InvalidOperationException){}try{I.I2cDevice.FromId("I2C1",new I.I2cConnectionSettings(0x40){BusSpeed=I.I2cBusSpeed.FastMode,SharingMode=I.I2cSharingMode.Shared});return 3;}catch(InvalidOperationException){}i.Dispose();
  var s=S.SpiDevice.FromId("SPI1",new S.SpiConnectionSettings(7){SharingMode=S.SpiSharingMode.Shared});Fault(-1);try{s.Dispose();return 4;}catch(InvalidOperationException){}try{s.Write(new byte[]{1});return 5;}catch(InvalidOperationException){}try{S.SpiDevice.FromId("SPI1",new S.SpiConnectionSettings(7){SharingMode=S.SpiSharingMode.Shared});return 6;}catch(InvalidOperationException){}s.Dispose();using(var retry=S.SpiDevice.FromId("SPI1",new S.SpiConnectionSettings(7))){retry.Write(new byte[]{2});}return 255;
 }
}
