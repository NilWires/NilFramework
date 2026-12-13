using System;
using System.IO;
using System.IO.Ports;
using NilFramework.Scheduling;
namespace NilFramework.Samples.UartHardwareLoopback;
public static class Program
{
 [System.Runtime.InteropServices.DllImport("nilframework",EntryPoint="uart_probe_stage",CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]static extern void Stage(int value);
 static int events,errors;static SerialPort? active;
 static void Received(object sender,SerialDataReceivedEventArgs e){if(sender!=active || e.EventType!=SerialData.Chars)errors++;events++;}
 public static int Main(int iteration){
  int checks=0;events=errors=0;Stage(1);
  using(var port=new SerialPort("COM1",115200)){
   active=port;
   try{
    port.ReadTimeout=100;port.WriteTimeout=100;Stage(2);port.Open();if(port.IsOpen)checks|=1;Stage(3);
    byte[] tx=new byte[256],rx=new byte[256];for(int i=0;i<tx.Length;i++)tx[i]=(byte)(i+iteration);
    Stage(30);port.Write(tx,0,tx.Length);Stage(31);int count=0;while(count<rx.Length)count+=port.Read(rx,count,rx.Length-count);
    bool equal=true;for(int i=0;i<rx.Length;i++)if(rx[i]!=tx[i])equal=false;if(equal)checks|=2;
    Stage(4);port.WriteLine("NilFramework \u03b1\u4e2d UART");if(port.ReadLine()=="NilFramework \u03b1\u4e2d UART")checks|=4;
    Stage(5);port.DataReceived+=Received;port.Write(new byte[]{17,34,51},0,3);System.Device.DelayHelper.DelayMicroseconds(2000,true);Scheduler.RunOnce();
    if(events>=1 && errors==0 && port.BytesToRead==3)checks|=8;
    if(port.ReadByte()==17 && port.ReadByte()==34 && port.ReadByte()==51)checks|=16;
    port.DataReceived-=Received;int before=events;port.Write(new byte[]{68},0,1);System.Device.DelayHelper.DelayMicroseconds(2000,true);Scheduler.RunOnce();
    if(events==before && port.ReadByte()==68)checks|=32;
    Stage(6);port.ReadTimeout=5;try{port.ReadByte();}catch(TimeoutException){checks|=64;}
    Stage(7);Stream old=port.BaseStream;port.Close();port.Open();port.Write(new byte[]{85},0,1);
    bool stale=false;try{old.ReadByte();}catch(InvalidOperationException){stale=true;}
    if(stale && port.ReadByte()==85)checks|=128;
   }finally{active=null;}
  }
  Stage(8);return checks;
 }
}
