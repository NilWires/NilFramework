using System;
using System.Device.Gpio;
using System.Device.Spi;
using System.Device.I2c;
public sealed class DerivedSpiProbe:SpiDevice {
 public DerivedSpiProbe(SpiConnectionSettings settings):base(settings){}
 public void CloseThroughBase()=>Dispose(false);
}
public static class ManagedProbe {
 public static int Run(int value) {
  var gpio=new GpioController();gpio.OpenPin(2,PinMode.Output);gpio.Write(2,PinValue.High);
  int result=gpio.Read(2).Equals(PinValue.High)?1:0;gpio.Dispose();
  var spi=new DerivedSpiProbe(new SpiConnectionSettings(0,7){ClockFrequency=1000000});
  bool duplicate=false;
  try{SpiDevice.Create(new SpiConnectionSettings(0,7){ClockFrequency=1000000});}
  catch(SpiDeviceAlreadyInUseException error){duplicate=error.ToString()==error.Message;}
  if(!duplicate)throw new Exception("SPI duplicate classification failed");
  var tx=new byte[]{(byte)value,17,31};var rx=new byte[3];spi.TransferFullDuplex(new SpanByte(tx),new SpanByte(rx));result+=rx[0]+rx[1]+rx[2];
  spi.Write(new SpanByte(tx));spi.Read(new SpanByte(rx));if(rx[0]!=0||rx[2]!=0)throw new Exception("Invalid dummy data");spi.CloseThroughBase();spi.Dispose();
  var i2c=I2cDevice.Create(new I2cConnectionSettings(0,72,I2cBusSpeed.FastMode));
  var transfer=i2c.WriteRead(new SpanByte(tx,0,1),new SpanByte(rx));
  result+=(int)transfer.BytesTransferred*100+(int)transfer.Status*1000+rx[0]+rx[1]+rx[2];i2c.Dispose();
  return result;
 }
}
