using System;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
namespace SocketTests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="socket_model_fault",CallingConvention=CallingConvention.Cdecl)]static extern void Fault(int kind);
 [DllImport("nilframework",EntryPoint="socket_model_option",CallingConvention=CallingConvention.Cdecl)]static extern int Option(int field);
 [DllImport("nilframework",EntryPoint="socket_model_options_reinit",CallingConvention=CallingConvention.Cdecl)]static extern int OptionsReinit();
 public static int OptionsUnavailable(){using var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);try{s.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);return 1;}catch(NotSupportedException){}return 255;}
 public static int Options(){
  if(Uri.UriSchemeWs!="ws" || Uri.UriSchemeWss!="wss")return 16;
  var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
  int before=Option(3);
  using(s){
   if(OptionsReinit()!=-10024)return 1;
   s.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
   if(Option(0)!=65535 || Option(1)!=4 || Option(2)!=1)return 2;
   s.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.KeepAlive,false);
   if(Option(0)!=65535 || Option(1)!=8 || Option(2)!=0)return 3;
   s.SetSocketOption(SocketOptionLevel.Tcp,SocketOptionName.NoDelay,true);
   if(Option(0)!=6 || Option(1)!=1 || Option(2)!=1 || Option(3)!=before+3)return 4;
   try{s.SetSocketOption((SocketOptionLevel)17,SocketOptionName.NoDelay,true);return 5;}catch(SocketException e){if(e.SocketErrorCode!=SocketError.ProtocolOption)return 6;}
   try{s.SetSocketOption(SocketOptionLevel.Socket,(SocketOptionName)987,true);return 7;}catch(SocketException e){if(e.SocketErrorCode!=SocketError.ProtocolOption)return 8;}
   Fault(11);try{s.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.KeepAlive,true);return 9;}catch(SocketException e){if(e.SocketErrorCode!=SocketError.NetworkDown)return 10;}
   Fault(12);try{s.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.KeepAlive,true);return 11;}catch(SocketException e){if(e.SocketErrorCode!=SocketError.Fault)return 12;}
   s.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.KeepAlive,true);
  }
  try{s.SetSocketOption(SocketOptionLevel.Tcp,SocketOptionName.NoDelay,false);return 13;}catch(ObjectDisposedException){}
  using var udp=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
  try{udp.SetSocketOption(SocketOptionLevel.Tcp,SocketOptionName.NoDelay,true);return 14;}catch(SocketException e){if(e.SocketErrorCode!=SocketError.ProtocolOption)return 15;}
  udp.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
  return 255;
 }
 public static int Constructors(){
  using(var udp=new UdpClient(new IPEndPoint(IPAddress.Any,8123))){if(((IPEndPoint)udp.Client.LocalEndPoint).Port!=8123)return 1;}
  using(var udp=new UdpClient("127.0.0.1",17)){if(!udp.Client.Connected || ((IPEndPoint)udp.Client.RemoteEndPoint).Port!=17)return 2;}
  using(var udp=new UdpClient(AddressFamily.InterNetworkV6)){udp.Connect("::1",42);if(((IPEndPoint)udp.Client.RemoteEndPoint).Address.ToString()!="::1")return 3;}
  try{new UdpClient((IPEndPoint)null);return 4;}catch(ArgumentNullException){}
  try{new UdpClient((string)null,17);return 5;}catch(ArgumentNullException){}
  try{new UdpClient("127.0.0.1",65536);return 6;}catch(ArgumentOutOfRangeException){}
  try{new UdpClient("::1",17);return 7;}catch(SocketException e){if(e.SocketErrorCode!=SocketError.AddressFamilyNotSupported)return 8;}
  Fault(5);try{new UdpClient("127.0.0.1",17);return 9;}catch(SocketException e){if(e.SocketErrorCode!=SocketError.ConnectionRefused)return 10;}
  using(var retry=new UdpClient("127.0.0.1",17)){}return 255;
 }
 public static int MulticastUnavailable(){using var udp=new UdpClient();try{udp.JoinMulticastGroup(IPAddress.Parse("239.0.0.1"));return 1;}catch(NotSupportedException){}return 255;}
 public static int Multicast(){
  using(var udp=new UdpClient(1900)){var group=IPAddress.Parse("239.255.255.250");udp.JoinMulticastGroup(group);try{udp.JoinMulticastGroup(group);return 1;}catch(SocketException e){if(e.ErrorCode!=10048)return 2;}udp.DropMulticastGroup(group);Fault(8);try{udp.JoinMulticastGroup(group);return 3;}catch(SocketException e){if(e.ErrorCode!=10050)return 4;}udp.JoinMulticastGroup(group);
   try{udp.JoinMulticastGroup(IPAddress.Loopback);return 5;}catch(ArgumentException){}try{udp.DropMulticastGroup(null);return 6;}catch(ArgumentNullException){}
  }
  using(var udp=new UdpClient(AddressFamily.InterNetworkV6)){var group=IPAddress.Parse("ff02::1%9");udp.JoinMulticastGroup(group);udp.DropMulticastGroup(group);}
  var closed=new UdpClient();closed.Dispose();try{closed.JoinMulticastGroup(IPAddress.Parse("239.0.0.1"));return 7;}catch(ObjectDisposedException){}return 255;
 }
 [DllImport("nilframework",EntryPoint="socket_model_poll_timeout",CallingConvention=CallingConvention.Cdecl)]static extern int PollTimeout();
 [DllImport("nilframework",EntryPoint="socket_model_poll_reinit",CallingConvention=CallingConvention.Cdecl)]static extern int PollReinit();
 public static int PollUnavailable(){using(var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){try{s.Poll(0,SelectMode.SelectRead);return 1;}catch(NotSupportedException){}}return 255;}
 public static int Poll(){
  var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
  using(s){s.Connect(new IPEndPoint(IPAddress.Loopback,8080));
   if(PollReinit()!=-10024)return 12;
   if(s.Poll(0,SelectMode.SelectRead) || !s.Poll(1500001,SelectMode.SelectWrite) || PollTimeout()!=1500001 || s.Poll(0,SelectMode.SelectError))return 1;
   if(!s.Poll(-1,SelectMode.SelectWrite) || PollTimeout()!=-1)return 2;
   try{s.Poll(-2,SelectMode.SelectRead);return 3;}catch(ArgumentOutOfRangeException){}
   try{s.Poll(0,(SelectMode)3);return 4;}catch(ArgumentOutOfRangeException){}
   Fault(9);try{s.Poll(0,SelectMode.SelectRead);return 5;}catch(SocketException e){if(e.ErrorCode!=10050)return 6;}
   Fault(10);try{s.Poll(0,SelectMode.SelectRead);return 7;}catch(SocketException e){if(e.ErrorCode!=10014)return 8;}
   var sent=new byte[]{1,2,3};if(s.Send(sent)!=2 || s.Send(sent,2,1,SocketFlags.None)!=1 || !s.Poll(0,SelectMode.SelectRead))return 9;
   var data=new byte[4];if(s.Receive(data)!=2 || s.Receive(data)!=2 || s.Available!=0 || !s.Poll(0,SelectMode.SelectRead) || s.Receive(data)!=0)return 10;
  }
  try{s.Poll(0,SelectMode.SelectRead);return 11;}catch(ObjectDisposedException){}
  return 255;
 }
 [DllImport("nilframework",EntryPoint="socket_model_stepwise",CallingConvention=CallingConvention.Cdecl)]static extern void Stepwise(int on);
 [DllImport("nilframework",EntryPoint="socket_model_stepwise_polls",CallingConvention=CallingConvention.Cdecl)]static extern int StepwisePolls();
 // A provider with a connect that does not wait: the socket polls until the attempt has ended.
 public static int Connect(){
  var target=new IPEndPoint(IPAddress.Parse("192.0.2.20"),80);
  Stepwise(1);
  try{
   using(var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
    s.Connect(target);if(!s.Connected || StepwisePolls()!=2 || ((IPEndPoint)s.RemoteEndPoint).Port!=80)return 1;
    if(s.Send(new byte[]{1,2,3},0,2,SocketFlags.None)!=2 || s.Send(new byte[]{3})!=1)return 2;
    var data=new byte[4];if(s.Receive(data)!=2 || s.Receive(data)!=2 || s.Receive(data)!=0)return 3;
   }
   using(var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
    Fault(5);try{s.Connect(target);return 4;}catch(SocketException e){if(e.ErrorCode!=10061 || s.Connected)return 5;}
   }
   using(var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
    Fault(13);try{s.Connect(target);return 6;}catch(SocketException e){if(e.ErrorCode!=10060 || s.Connected)return 7;}
    try{s.Send(new byte[]{1});return 8;}catch(SocketException e){if(e.ErrorCode!=10057)return 9;}
   }
  }finally{Stepwise(0);}
  return 255;
 }
 public static int Tcp(){using(var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
  socket.ReceiveTimeout=25;socket.SendTimeout=30;socket.Connect(new IPEndPoint(IPAddress.Parse("192.0.2.20"),80));if(!socket.Connected)return 1;
  if(((IPEndPoint)socket.RemoteEndPoint).Port!=80 || ((IPEndPoint)socket.LocalEndPoint).Address.ToString()!="192.0.2.10")return 2;
  byte[] request={99,1,2,3,99};int at=1;while(at<4){int n=socket.Send(request,at,4-at,SocketFlags.None);if(n<=0)return 3;at+=n;}
  if(socket.Available!=4)return 4;byte[] reply={99,99,99,99,99,99};at=1;
  while(at<5){int n=socket.Receive(reply,at,5-at,SocketFlags.None);if(n<=0)return 5;at+=n;}
  if(reply[0]!=99 || reply[5]!=99 || reply[1]!=9 || reply[2]!=8 || reply[3]!=7 || reply[4]!=6)return 6;
  if(socket.Receive(new byte[1])!=0 || socket.Connected)return 7;
 }return 255;}
 public static int Udp6(){using(var socket=new Socket(AddressFamily.InterNetworkV6,SocketType.Dgram,ProtocolType.Udp)){
  socket.ReceiveTimeout=12;socket.Bind(new IPEndPoint(IPAddress.IPv6Any,7));var target=new IPEndPoint(IPAddress.Parse("fe80::20%9"),7000);
  if(socket.SendTo(new byte[]{4,5,6},target)!=3)return 1;EndPoint peer=new IPEndPoint(IPAddress.IPv6Any,0);byte[] b={99,99,99,99,99};
  if(socket.ReceiveFrom(b,1,3,SocketFlags.Peek,ref peer)!=3 || !peer.Equals(target) || socket.Available!=3)return 2;
  if(socket.ReceiveFrom(b,1,3,SocketFlags.None,ref peer)!=3 || b[0]!=99 || b[4]!=99 || b[1]!=6 || b[2]!=5 || b[3]!=4)return 3;
  if(socket.SendTo(new byte[0],target)!=0 || socket.ReceiveFrom(new byte[0],ref peer)!=0 || !peer.Equals(target))return 4;
  try{socket.ReceiveFrom(b,ref peer);return 5;}catch(SocketException e){if(e.SocketErrorCode!=SocketError.TimedOut)return 6;}
 }return 255;}
 public static int Failures(){
  var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);Fault(5);
  try{socket.Connect(IPAddress.Loopback,80);return 1;}catch(SocketException e){if(e.ErrorCode!=10061 || socket.Connected)return 2;}
  socket.Connect(IPAddress.Loopback,80);socket.ReceiveTimeout=1;Fault(4);try{socket.Receive(new byte[1]);return 3;}catch(SocketException e){if(e.ErrorCode!=10060 || !socket.Connected)return 4;}
  Fault(1);try{socket.Receive(new byte[2]);return 5;}catch(SocketException e){if(e.ErrorCode!=10014)return 6;}
  Fault(2);try{socket.Dispose();return 7;}catch(SocketException){}
  try{socket.Send(new byte[1]);return 8;}catch(SocketException e){if(e.ErrorCode!=10038)return 9;}
  using(var next=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){}socket.Dispose();socket.Dispose();
  try{socket.Send(new byte[1]);return 10;}catch(ObjectDisposedException){}
  using(var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
   try{s.Send(new byte[2],1,2,SocketFlags.None);return 11;}catch(ArgumentException){}
   try{s.ReceiveTimeout=-2;return 12;}catch(ArgumentOutOfRangeException){}
   try{s.Connect(new IPEndPoint(IPAddress.IPv6Loopback,80));return 13;}catch(ArgumentException){}
  }
  var retained=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);Fault(6);
  try{retained.Dispose();return 14;}catch(SocketException){}
  try{new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);return 15;}catch(SocketException e){if(e.ErrorCode!=10055)return 16;}
  Fault(0);retained.Dispose();
  return 255;
 }
 public static int Unavailable(){try{new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);return 1;}catch(NotSupportedException){}return 255;}
 public static int Streams(){
  var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);socket.Connect(IPAddress.Loopback,80);
  var stream=new NetworkStream(socket,false);
  using(stream){
   if(stream.CanSeek || stream.Length!=0)return 8;
   stream.ReadTimeout=10;stream.WriteTimeout=int.MaxValue;if(stream.ReadTimeout!=10 || stream.WriteTimeout!=int.MaxValue)return 1;
   stream.Write(new byte[]{1,2,3},0,3);if(!stream.DataAvailable || stream.Length!=4)return 2;byte[] reply=new byte[4];int at=0;while(at<4){at+=stream.Read(reply,at,4-at);if(stream.Length!=4-at)return 9;}
   if(reply[0]!=9 || reply[3]!=6 || stream.ReadByte()!=-1)return 3;
  }
  try{long ignored=stream.Length;return 10;}catch(ObjectDisposedException){}
  socket.Dispose();
  using(var udp=new UdpClient(7)){udp.Client.ReceiveTimeout=10;var target=new IPEndPoint(IPAddress.Parse("192.0.2.20"),7000);if(udp.Send(new byte[]{4,5,6},target)!=3)return 4;
   IPEndPoint peer=null;byte[] data=new byte[3];if(udp.Receive(data,ref peer)!=3 || !peer.Equals(target) || data[0]!=6 || data[2]!=4)return 5;
  }
  var owned=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);owned.Connect(IPAddress.Loopback,80);var owner=new NetworkStream(owned,true);Fault(2);try{owner.Dispose();return 6;}catch(SocketException){}owner.Dispose();try{owned.Receive(new byte[1]);return 7;}catch(ObjectDisposedException){}
  return 255;
 }
 public static int Server(){using(var listener=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
  listener.Bind(new IPEndPoint(IPAddress.Any,80));listener.Listen(3);listener.ReceiveTimeout=15;Fault(7);
  try{listener.Accept();return 1;}catch(SocketException e){if(e.ErrorCode!=10060)return 2;}
  using(var child=listener.Accept()){
   if(!child.Connected || ((IPEndPoint)child.LocalEndPoint).Port!=80 || ((IPEndPoint)child.RemoteEndPoint).Port!=30000)return 3;
   using(var stream=new NetworkStream(child)){byte[] request=new byte[3];int at=0;while(at<3)at+=stream.Read(request,at,3-at);if(request[0]!=1 || request[2]!=3)return 4;stream.Write(new byte[]{9,8,7,6},0,4);}
  }
  if(listener.Connected)return 5;
 }return 255;}
 public static int Capacity(){var sockets=new Socket[8];try{
  for(int i=0;i<8;i++)sockets[i]=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
  GC.Collect();try{new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);return 1;}catch(SocketException e){if(e.ErrorCode!=10024)return 2;}
 }finally{for(int i=0;i<sockets.Length;i++)if(sockets[i]!=null)sockets[i].Dispose();}return 255;}
}
