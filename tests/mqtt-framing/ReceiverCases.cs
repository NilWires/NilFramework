using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using NilFramework.Networking;
using NilFramework.Scheduling;
public static class MqttReceiverChecks
{
 [DllImport("nilframework",EntryPoint="mqtt_receive_mode",CallingConvention=CallingConvention.Cdecl)]static extern void Mode(int mode);
 [DllImport("nilframework",EntryPoint="mqtt_receive_advance",CallingConvention=CallingConvention.Cdecl)]static extern void Advance(int milliseconds);
 static Socket Open(){var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);socket.Connect(IPAddress.Loopback,1883);return socket;}
 static void Drive(Task task){for(int i=0;i<100 && !task.IsCompleted;i++){Advance(1);Scheduler.RunOnce();}if(!task.IsCompleted)throw new Exception("Receive stalled.");}
 static bool Equal(byte[] a,byte[] b){if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
 public static int Run(){
  using(var socket=Open())using(var receiver=new MqttFrameReceiver(socket,false,4096)){
   Mode(1);var first=receiver.ReceiveFrameAsync();Drive(first);if(!Equal(first.Result,new byte[]{0xd0,0}))return 1;
   var second=receiver.ReceiveFrameAsync();Drive(second);if(!Equal(second.Result,new byte[]{0x20,2,0,0}))return 2;
   Mode(2);using(var cancel=new CancellationTokenSource()){
    var partial=receiver.ReceiveFrameAsync(100,cancel.Token);Advance(1);Scheduler.RunOnce();if(partial.IsCompleted)return 3;
    cancel.Cancel();Drive(partial);if(!partial.IsCanceled)return 4;
    try{partial.GetAwaiter().GetResult();return 5;}catch(OperationCanceledException error){if(error.CancellationToken!=cancel.Token)return 6;}
   }
   Mode(3);var resumed=receiver.ReceiveFrameAsync();Drive(resumed);if(!Equal(resumed.Result,new byte[]{0x30,3,0xaa,0xbb,0xcc}))return 7;
   Mode(6);var timed=receiver.ReceiveFrameAsync(3);Drive(timed);try{timed.GetAwaiter().GetResult();return 8;}catch(TimeoutException){}
   if(receiver.IsFaulted)return 9;
   Mode(1);var zero=receiver.ReceiveFrameAsync(0);Drive(zero);try{zero.GetAwaiter().GetResult();return 10;}catch(TimeoutException){}
   using(var already=new CancellationTokenSource()){already.Cancel();var canceled=receiver.ReceiveFrameAsync(100,already.Token);Drive(canceled);if(!canceled.IsCanceled)return 11;}
   var retried=receiver.ReceiveFrameAsync();Drive(retried);if(!Equal(retried.Result,new byte[]{0xd0,0}))return 12;
   var remaining=receiver.ReceiveFrameAsync();Drive(remaining);if(remaining.Result.Length!=4)return 13;
   Mode(6);
   for(int i=0;i<40;i++)using(var source=new CancellationTokenSource()){
    var pending=receiver.ReceiveFrameAsync(Timeout.Infinite,source.Token);var busy=receiver.ReceiveFrameAsync();Drive(busy);try{busy.GetAwaiter().GetResult();return 14;}catch(InvalidOperationException){}
    source.Cancel();Drive(pending);if(!pending.IsCanceled)return 15;
   }
  }
  using(var socket=Open())using(var receiver=new MqttFrameReceiver(socket)){
   Mode(5);var malformed=receiver.ReceiveFrameAsync();Drive(malformed);try{malformed.GetAwaiter().GetResult();return 16;}catch(FormatException){}
   if(!receiver.IsFaulted)return 17;var refused=receiver.ReceiveFrameAsync();Drive(refused);try{refused.GetAwaiter().GetResult();return 18;}catch(InvalidOperationException){}
  }
  using(var socket=Open())using(var receiver=new MqttFrameReceiver(socket)){
   Mode(2);var truncated=receiver.ReceiveFrameAsync();Advance(1);Scheduler.RunOnce();Mode(4);Drive(truncated);try{truncated.GetAwaiter().GetResult();return 19;}catch(FormatException){}
  }
  var owned=Open();var owner=new MqttFrameReceiver(owned,true);Mode(6);var disposed=owner.ReceiveFrameAsync();owner.Dispose();owner.Dispose();Drive(disposed);try{disposed.GetAwaiter().GetResult();return 20;}catch(ObjectDisposedException){}
  try{owned.Receive(new byte[1]);return 21;}catch(ObjectDisposedException){}
  return 255;
 }
}
