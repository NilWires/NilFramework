using System;
using System.Net;
using System.Runtime.InteropServices;
using NilFramework.Scheduling;
namespace System.Net.Sockets;
public enum SocketType { Unknown=-1,Stream=1,Dgram=2,Raw=3 }
public enum ProtocolType { Unspecified=0,IP=0,Tcp=6,Udp=17 }
[Flags] public enum SocketFlags { None=0,OutOfBand=1,Peek=2,DontRoute=4,Truncated=256,ControlDataTruncated=512,Broadcast=1024,Multicast=2048,Partial=32768 }
public enum SelectMode { SelectRead=0,SelectWrite=1,SelectError=2 }
public enum SocketOptionLevel { Socket=65535,Tcp=6 }
public enum SocketOptionName { ReuseAddress=4,KeepAlive=8,NoDelay=1 }
public enum SocketShutdown { Receive=0,Send=1,Both=2 }
public enum SocketError { Success=0,SocketError=-1,AccessDenied=10013,Fault=10014,InvalidArgument=10022,TooManyOpenSockets=10024,WouldBlock=10035,NotSocket=10038,MessageSize=10040,ProtocolOption=10042,ProtocolNotSupported=10043,OperationNotSupported=10045,AddressFamilyNotSupported=10047,AddressAlreadyInUse=10048,NetworkDown=10050,NetworkUnreachable=10051,ConnectionAborted=10053,ConnectionReset=10054,NoBufferSpaceAvailable=10055,IsConnected=10056,NotConnected=10057,Shutdown=10058,TimedOut=10060,ConnectionRefused=10061,HostUnreachable=10065,HostNotFound=11001,TryAgain=11002,NoRecovery=11003,NoData=11004 }
public class SocketException : SystemException {
 public int ErrorCode {get;}
 public SocketError SocketErrorCode=>(SocketError)ErrorCode;
 public SocketException():this(-1){}
 public SocketException(SocketError socketError):this((int)socketError){}
 public SocketException(int errorCode):base("Socket error: "+errorCode.ToString()){ErrorCode=errorCode;}
}
public class Socket : IDisposable {
 private int handle,receiveTimeout,sendTimeout;
 private bool connected;
 public AddressFamily AddressFamily {get;}
 public SocketType SocketType {get;}
 public ProtocolType ProtocolType {get;}
 public Socket(AddressFamily addressFamily,SocketType socketType,ProtocolType protocolType){
  AddressFamily=addressFamily;SocketType=socketType;ProtocolType=protocolType;
  int h=Check(Open((int)addressFamily,(int)socketType,(int)protocolType));if(h==0)throw new SocketException((int)SocketError.NotSocket);handle=h;
 }
 private Socket(AddressFamily addressFamily,SocketType socketType,ProtocolType protocolType,bool accepted){AddressFamily=addressFamily;SocketType=socketType;ProtocolType=protocolType;connected=accepted;}
 private void Ready(){if(handle==0)throw new ObjectDisposedException(nameof(Socket));}
 internal int TlsSocketToken{get{Ready();return handle;}}
 internal int TlsCleanupToken=>handle;
 // The wait of a TLS stream for encrypted input, with the scheduler running. False after the
 // timeout; true when there is input, or when the wait has to stay in the native read.
 internal bool TlsAwaitInput(int timeout){
  Ready();if(Scheduler.IsPumping)return true;
  int ready=TlsReadable(handle,0);if(ready==-6)return true;
  long start=Scheduler.NowTicks;
  while(Check(ready)==0){
   if(Scheduler.NowTicks-start>=(long)timeout*TimeSpan.TicksPerMillisecond)return false;
   int ran=Scheduler.RunOnce();
   Ready();
   ready=TlsReadable(handle,ran!=0?0:1000);
  }
  return true;
 }
 // Whether a TLS stream can leave its waits to TlsAwaitInput: not inside a scheduler callback,
 // and only with a provider that can tell whether input has arrived.
 internal bool TlsCooperative{get{Ready();return !Scheduler.IsPumping && TlsReadable(handle,0)!=-6;}}
 // Whether encrypted input has arrived, without waiting; also usable inside a scheduler callback.
 // True as well when the provider cannot tell, so that the caller reads and finds out.
 internal bool TlsInputReady(){Ready();int ready=TlsReadable(handle,0);return ready==-6 || Check(ready)!=0;}
 [DllImport("nilframework",EntryPoint="hex_socket_tls_readable",CallingConvention=CallingConvention.Cdecl)]static extern int TlsReadable(int token,int microseconds);
 private int Check(int status){if(status==-6)throw new NotSupportedException("No socket provider installed.");if(status<0){if(status==-10054 || status==-10053 || status==-10057 || status==-10058)connected=false;throw new SocketException(-status);}return status;}
 private static void Range(byte[] buffer,int offset,int size){if(buffer==null)throw new ArgumentNullException(nameof(buffer));if(offset<0)throw new ArgumentOutOfRangeException(nameof(offset));if(size<0)throw new ArgumentOutOfRangeException(nameof(size));if(offset>buffer.Length || size>buffer.Length-offset)throw new ArgumentException("Invalid buffer range.");}
 private IPEndPoint Endpoint(EndPoint endpoint){if(endpoint==null)throw new ArgumentNullException(nameof(endpoint));if(endpoint is not IPEndPoint ip)throw new NotSupportedException("IP endpoint required.");if(ip.AddressFamily!=AddressFamily)throw new ArgumentException("Address family mismatch.",nameof(endpoint));return ip;}
 private static uint Scope(IPAddress ip)=>ip.AddressFamily==AddressFamily.InterNetworkV6?(uint)ip.ScopeId:0;
 public void SetSocketOption(SocketOptionLevel optionLevel,SocketOptionName optionName,bool optionValue){Ready();Check(SetBooleanOption(handle,(int)optionLevel,(int)optionName,optionValue?1:0));}
 [DllImport("nilframework",EntryPoint="hex_socket_set_boolean_option",CallingConvention=CallingConvention.Cdecl)]static extern int SetBooleanOption(int token,int level,int name,int value);
 public bool Connected=>handle!=0 && connected;
 public bool Poll(int microSeconds,SelectMode mode){Ready();if(microSeconds< -1)throw new ArgumentOutOfRangeException(nameof(microSeconds));if((int)mode<0 || (int)mode>2)throw new ArgumentOutOfRangeException(nameof(mode));return Check(NativePoll(handle,microSeconds,(int)mode))!=0;}
 [DllImport("nilframework",EntryPoint="hex_socket_poll",CallingConvention=CallingConvention.Cdecl)]static extern int NativePoll(int token,int microSeconds,int mode);
 public int Available {get{Ready();return Check(NativeAvailable(handle));}}
 public int ReceiveTimeout {get{Ready();return receiveTimeout;}set{Ready();if(value< -1)throw new ArgumentOutOfRangeException(nameof(value));receiveTimeout=value<0?0:value;}}
 public int SendTimeout {get{Ready();return sendTimeout;}set{Ready();if(value< -1)throw new ArgumentOutOfRangeException(nameof(value));sendTimeout=value<0?0:value;}}
 internal void Multicast(IPAddress group,bool join){
  Ready();if(group==null)throw new ArgumentNullException(nameof(group));if(group.AddressFamily!=AddressFamily)throw new ArgumentException("Address family mismatch.",nameof(group));
  byte[] bytes=group.GetAddressBytes();if((AddressFamily==AddressFamily.InterNetwork && (bytes[0]<224 || bytes[0]>239)) || (AddressFamily==AddressFamily.InterNetworkV6 && bytes[0]!=255))throw new ArgumentException("Multicast group required.",nameof(group));
  Check(NativeMulticast(handle,join?1:0,bytes,(int)AddressFamily,Scope(group)));
 }
 [DllImport("nilframework",EntryPoint="hex_socket_multicast",CallingConvention=CallingConvention.Cdecl)]static extern int NativeMulticast(int token,int join,byte[] group,int family,uint interfaceIndex);
 public void Bind(EndPoint localEP){Ready();var ep=Endpoint(localEP);var b=ep.Address.GetAddressBytes();Check(NativeBind(handle,b,(int)AddressFamily,Scope(ep.Address),ep.Port));}
 // A wait in Connect, Accept, Send and Receive runs the scheduler, so timers and events of the
 // application keep working. Inside a scheduler callback, or with a provider that cannot poll,
 // the wait stays in the native call.
 private bool Await(SelectMode mode,int timeout,bool stream=true){
  // A stream socket without a connection never becomes ready; the native call reports why.
  if(Scheduler.IsPumping || (stream && SocketType==SocketType.Stream && !connected))return true;
  int ready=NativePoll(handle,0,(int)mode);if(ready==-6)return true;
  long start=Scheduler.NowTicks;
  while(Check(ready)==0){
   if(timeout>0 && Scheduler.NowTicks-start>=(long)timeout*TimeSpan.TicksPerMillisecond)return false;
   int ran=Scheduler.RunOnce();
   Ready();
   // The provider's short wait is the idle sleep; it ends early when the socket becomes ready.
   ready=NativePoll(handle,ran!=0?0:1000,(int)mode);
  }
  return true;
 }
 private void Wait(SelectMode mode,int timeout,bool stream=true){if(!Await(mode,timeout,stream))throw new SocketException((int)SocketError.TimedOut);}
 public void Connect(EndPoint remoteEP){
  Ready();var ep=Endpoint(remoteEP);var b=ep.Address.GetAddressBytes();
  int state=Scheduler.IsPumping?-6:ConnectBegin(handle,b,(int)AddressFamily,Scope(ep.Address),ep.Port);
  if(state==-6)Check(NativeConnect(handle,b,(int)AddressFamily,Scope(ep.Address),ep.Port));
  else{
   // The provider reports a finished attempt, failed or not, as writable.
   while(Check(state)!=0){Await(SelectMode.SelectWrite,0,false);state=ConnectFinish(handle);}
  }
  connected=true;
 }
 public void Connect(IPAddress address,int port)=>Connect(new IPEndPoint(address,port));
 public void Listen(int backlog){Ready();if(backlog<0)throw new ArgumentOutOfRangeException(nameof(backlog));Check(NativeListen(handle,backlog));}
 public Socket Accept(){Ready();var child=new Socket(AddressFamily,SocketType,ProtocolType,true);Wait(SelectMode.SelectRead,receiveTimeout,false);int h=Check(NativeAccept(handle,receiveTimeout));if(h==0)throw new SocketException((int)SocketError.NotSocket);child.handle=h;return child;}
 private EndPoint GetEndpoint(int remote){Ready();var bytes=new byte[16];int family,port;uint scope;Check(NativeEndpoint(handle,remote,bytes,out family,out scope,out port));return Decode(bytes,family,scope,port);}
 private static IPEndPoint Decode(byte[] bytes,int family,uint scope,int port){
  if((family!=2 && family!=23) || port<0 || port>65535 || (family==2 && scope!=0))throw new SocketException((int)SocketError.Fault);
  IPAddress address;if(family==2){var v4=new byte[4];Array.Copy(bytes,v4,4);address=new IPAddress(v4);}else address=new IPAddress(bytes,scope);return new IPEndPoint(address,port);
 }
 public EndPoint LocalEndPoint=>GetEndpoint(0);
 public EndPoint RemoteEndPoint=>GetEndpoint(1);
 public int Send(byte[] buffer)=>Send(buffer,0,buffer==null?0:buffer.Length,SocketFlags.None);
 public int Send(byte[] buffer,SocketFlags socketFlags)=>Send(buffer,0,buffer==null?0:buffer.Length,socketFlags);
 public int Send(byte[] buffer,int size,SocketFlags socketFlags)=>Send(buffer,0,size,socketFlags);
 public int Send(byte[] buffer,int offset,int size,SocketFlags socketFlags){Range(buffer,offset,size);Ready();Wait(SelectMode.SelectWrite,sendTimeout);return Check(NativeSend(handle,buffer,offset,size,(int)socketFlags,sendTimeout));}
 public int Receive(byte[] buffer)=>Receive(buffer,0,buffer==null?0:buffer.Length,SocketFlags.None);
 public int Receive(byte[] buffer,SocketFlags socketFlags)=>Receive(buffer,0,buffer==null?0:buffer.Length,socketFlags);
 public int Receive(byte[] buffer,int size,SocketFlags socketFlags)=>Receive(buffer,0,size,socketFlags);
 public int Receive(byte[] buffer,int offset,int size,SocketFlags socketFlags){Range(buffer,offset,size);Ready();Wait(SelectMode.SelectRead,receiveTimeout);int n=Check(NativeReceive(handle,buffer,offset,size,(int)socketFlags,receiveTimeout));if(n==0 && size!=0 && SocketType==SocketType.Stream)connected=false;return n;}
 public int SendTo(byte[] buffer,EndPoint remoteEP)=>SendTo(buffer,0,buffer==null?0:buffer.Length,SocketFlags.None,remoteEP);
 public int SendTo(byte[] buffer,SocketFlags socketFlags,EndPoint remoteEP)=>SendTo(buffer,0,buffer==null?0:buffer.Length,socketFlags,remoteEP);
 public int SendTo(byte[] buffer,int size,SocketFlags socketFlags,EndPoint remoteEP)=>SendTo(buffer,0,size,socketFlags,remoteEP);
 public int SendTo(byte[] buffer,int offset,int size,SocketFlags socketFlags,EndPoint remoteEP){Range(buffer,offset,size);Ready();var ep=Endpoint(remoteEP);var address=ep.Address.GetAddressBytes();Wait(SelectMode.SelectWrite,sendTimeout);return Check(NativeSendTo(handle,buffer,offset,size,(int)socketFlags,address,(int)AddressFamily,Scope(ep.Address),ep.Port,sendTimeout));}
 public int ReceiveFrom(byte[] buffer,ref EndPoint remoteEP)=>ReceiveFrom(buffer,0,buffer==null?0:buffer.Length,SocketFlags.None,ref remoteEP);
 public int ReceiveFrom(byte[] buffer,SocketFlags socketFlags,ref EndPoint remoteEP)=>ReceiveFrom(buffer,0,buffer==null?0:buffer.Length,socketFlags,ref remoteEP);
 public int ReceiveFrom(byte[] buffer,int size,SocketFlags socketFlags,ref EndPoint remoteEP)=>ReceiveFrom(buffer,0,size,socketFlags,ref remoteEP);
 public int ReceiveFrom(byte[] buffer,int offset,int size,SocketFlags socketFlags,ref EndPoint remoteEP){Range(buffer,offset,size);Ready();Endpoint(remoteEP);var address=new byte[16];int family,port;uint scope;Wait(SelectMode.SelectRead,receiveTimeout);int n=Check(NativeReceiveFrom(handle,buffer,offset,size,(int)socketFlags,address,out family,out scope,out port,receiveTimeout));remoteEP=Decode(address,family,scope,port);return n;}
 public void Shutdown(SocketShutdown how){Ready();if(how<SocketShutdown.Receive || how>SocketShutdown.Both)throw new ArgumentOutOfRangeException(nameof(how));Check(NativeShutdown(handle,(int)how));if(how==SocketShutdown.Both)connected=false;}
 public void Close()=>Dispose();
 public void Dispose(){Dispose(true);}
 protected virtual void Dispose(bool disposing){if(handle==0)return;connected=false;Check(NativeClose(handle));handle=0;}
 [DllImport("nilframework",EntryPoint="hex_socket_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open(int family,int type,int protocol);
 [DllImport("nilframework",EntryPoint="hex_socket_close",CallingConvention=CallingConvention.Cdecl)]static extern int NativeClose(int token);
 [DllImport("nilframework",EntryPoint="hex_socket_bind",CallingConvention=CallingConvention.Cdecl)]static extern int NativeBind(int token,byte[] address,int family,uint scope,int port);
 [DllImport("nilframework",EntryPoint="hex_socket_connect",CallingConvention=CallingConvention.Cdecl)]static extern int NativeConnect(int token,byte[] address,int family,uint scope,int port);
 [DllImport("nilframework",EntryPoint="hex_socket_connect_begin",CallingConvention=CallingConvention.Cdecl)]static extern int ConnectBegin(int token,byte[] address,int family,uint scope,int port);
 [DllImport("nilframework",EntryPoint="hex_socket_connect_finish",CallingConvention=CallingConvention.Cdecl)]static extern int ConnectFinish(int token);
 [DllImport("nilframework",EntryPoint="hex_socket_send",CallingConvention=CallingConvention.Cdecl)]static extern int NativeSend(int token,byte[] buffer,int offset,int count,int flags,int timeout);
 [DllImport("nilframework",EntryPoint="hex_socket_receive",CallingConvention=CallingConvention.Cdecl)]static extern int NativeReceive(int token,byte[] buffer,int offset,int count,int flags,int timeout);
 [DllImport("nilframework",EntryPoint="hex_socket_send_to",CallingConvention=CallingConvention.Cdecl)]static extern int NativeSendTo(int token,byte[] buffer,int offset,int count,int flags,byte[] address,int family,uint scope,int port,int timeout);
 [DllImport("nilframework",EntryPoint="hex_socket_receive_from",CallingConvention=CallingConvention.Cdecl)]static extern int NativeReceiveFrom(int token,byte[] buffer,int offset,int count,int flags,byte[] address,out int family,out uint scope,out int port,int timeout);
 [DllImport("nilframework",EntryPoint="hex_socket_endpoint",CallingConvention=CallingConvention.Cdecl)]static extern int NativeEndpoint(int token,int remote,byte[] address,out int family,out uint scope,out int port);
 [DllImport("nilframework",EntryPoint="hex_socket_available",CallingConvention=CallingConvention.Cdecl)]static extern int NativeAvailable(int token);
 [DllImport("nilframework",EntryPoint="hex_socket_shutdown",CallingConvention=CallingConvention.Cdecl)]static extern int NativeShutdown(int token,int how);
 [DllImport("nilframework",EntryPoint="hex_socket_listen",CallingConvention=CallingConvention.Cdecl)]static extern int NativeListen(int token,int backlog);
 [DllImport("nilframework",EntryPoint="hex_socket_accept",CallingConvention=CallingConvention.Cdecl)]static extern int NativeAccept(int token,int timeout);
}
