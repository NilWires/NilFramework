using System;
using System.Runtime.InteropServices;
using System.Device.Gpio;
using System.Device.Spi;
using System.Device.I2c;
using NilFramework.Devices;
using NilFramework.Scheduling;
public static class ManagedAsyncProbe {
 [DllImport("nilframework",EntryPoint="hex_test_step",CallingConvention=CallingConvention.Cdecl)] private static extern int Step();
 [DllImport("nilframework",EntryPoint="hex_test_edge",CallingConvention=CallingConvention.Cdecl)] private static extern int Edge(int pin,int level);
 [DllImport("nilframework",EntryPoint="hex_test_collect",CallingConvention=CallingConvention.Cdecl)] private static extern int Collect();
 private static int events;
 private static void Changed(object sender,PinValueChangedEventArgs e){events+=(int)e.ChangeType;}
 private static void Finish(DeviceOperation op){for(int j=0;j<8&&!op.Poll();j++)Step();if(!op.Poll())throw new Exception("Operation stuck");}
 public static int Run(int value){
  var gpio=new GpioController();gpio.OpenPin(2,PinMode.Input);gpio.RegisterCallbackForPinValueChangedEvent(2,PinEventTypes.Rising|PinEventTypes.Falling,Changed);
  Edge(2,1);Edge(2,0);Scheduler.RunOnce();int result=events;gpio.Dispose();
  var spi=SpiDevice.Create(new SpiConnectionSettings(0,7){ClockFrequency=1000000});var tx=new byte[]{(byte)value,17,31};var rx=new byte[3];
  var op=spi.BeginTransferFullDuplex(new SpanByte(tx),new SpanByte(rx));
  var garbage=new byte[128];garbage[0]=1;Collect();Finish(op);
  result+=rx[0]+rx[1]+rx[2]+op.Transferred*100;op.Dispose();
  rx[0]=99;op=spi.BeginTransferFullDuplex(new SpanByte(tx),new SpanByte(rx));op.Cancel();Finish(op);if(op.State!=DeviceOperationState.Cancelled||rx[0]!=99)throw new Exception("Cancellation published data");op.Dispose();spi.Dispose();
  var i2c=I2cDevice.Create(new I2cConnectionSettings(0,72,I2cBusSpeed.FastMode));op=i2c.BeginWriteRead(new SpanByte(tx,0,1),new SpanByte(rx));Collect();Finish(op);
  result+=rx[0]+rx[1]+rx[2]+op.Transferred*100+op.NativeResult*1000;op.Dispose();i2c.Dispose();return result;
 }
}
