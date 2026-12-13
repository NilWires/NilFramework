using System;
using System.IO;
using System.Net;
namespace System.Net.Sockets;
public class UdpClient : IDisposable {
 private readonly Socket socket;
 public Socket Client=>socket;
 public int Available=>socket.Available;
 public UdpClient():this(AddressFamily.InterNetwork){}
 public UdpClient(AddressFamily family){socket=new Socket(family,SocketType.Dgram,ProtocolType.Udp);}
 public UdpClient(int port):this(port,AddressFamily.InterNetwork){}
 public UdpClient(int port,AddressFamily family){
  if(family!=AddressFamily.InterNetwork && family!=AddressFamily.InterNetworkV6)throw new ArgumentException("IP family required.",nameof(family));
  var endpoint=new IPEndPoint(family==AddressFamily.InterNetwork?IPAddress.Any:IPAddress.IPv6Any,port);
  var candidate=new Socket(family,SocketType.Dgram,ProtocolType.Udp);try{candidate.Bind(endpoint);socket=candidate;}catch{candidate.Dispose();throw;}
 }
 public UdpClient(IPEndPoint localEP){
  if(localEP==null)throw new ArgumentNullException(nameof(localEP));
  var candidate=new Socket(localEP.AddressFamily,SocketType.Dgram,ProtocolType.Udp);
  try{candidate.Bind(localEP);socket=candidate;}catch{candidate.Dispose();throw;}
 }
 public UdpClient(string hostname,int port){
  if(hostname==null)throw new ArgumentNullException(nameof(hostname));
  if(port<0 || port>65535)throw new ArgumentOutOfRangeException(nameof(port));
  var endpoint=HostEndpoint(hostname,port,AddressFamily.InterNetwork);
  var candidate=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
  try{candidate.Connect(endpoint);socket=candidate;}catch{candidate.Dispose();throw;}
 }
 private static IPEndPoint HostEndpoint(string hostname,int port,AddressFamily family){
  if(hostname==null)throw new ArgumentNullException(nameof(hostname));
  if(port<0 || port>65535)throw new ArgumentOutOfRangeException(nameof(port));
  var addresses=Dns.GetHostAddresses(hostname);
  for(int i=0;i<addresses.Length;i++)if(addresses[i].AddressFamily==family)return new IPEndPoint(addresses[i],port);
  throw new SocketException((int)SocketError.AddressFamilyNotSupported);
 }
 public void Connect(string hostname,int port)=>socket.Connect(HostEndpoint(hostname,port,socket.AddressFamily));
 public void Connect(IPEndPoint endPoint)=>socket.Connect(endPoint);
 public void Connect(IPAddress address,int port)=>socket.Connect(address,port);
 public int Send(byte[] dgram,IPEndPoint endPoint)=>socket.SendTo(dgram,endPoint);
 public int Send(byte[] dgram,int bytes,IPEndPoint endPoint)=>socket.SendTo(dgram,0,bytes,SocketFlags.None,endPoint);
 public int Send(byte[] dgram)=>socket.Send(dgram);
 public int Send(byte[] dgram,int bytes)=>socket.Send(dgram,0,bytes,SocketFlags.None);
 public int Receive(byte[] buffer,ref IPEndPoint remoteEP){EndPoint peer=remoteEP??new IPEndPoint(socket.AddressFamily==AddressFamily.InterNetwork?IPAddress.Any:IPAddress.IPv6Any,0);int count=socket.ReceiveFrom(buffer,ref peer);remoteEP=(IPEndPoint)peer;return count;}
 public void JoinMulticastGroup(IPAddress multicastAddr)=>socket.Multicast(multicastAddr,true);
 public void DropMulticastGroup(IPAddress multicastAddr)=>socket.Multicast(multicastAddr,false);
 public void Close()=>Dispose();
 public void Dispose(){socket.Dispose();}
}
public class NetworkStream : Stream {
 private readonly Socket socket;
 private readonly bool ownsSocket,readable,writable;
 private bool disposed,closeComplete;
 public NetworkStream(Socket socket):this(socket,global::System.IO.FileAccess.ReadWrite,false){}
 public NetworkStream(Socket socket,bool ownsSocket):this(socket,global::System.IO.FileAccess.ReadWrite,ownsSocket){}
 public NetworkStream(Socket socket,global::System.IO.FileAccess access):this(socket,access,false){}
 public NetworkStream(Socket socket,global::System.IO.FileAccess access,bool ownsSocket){
  if(socket==null)throw new ArgumentNullException(nameof(socket));if(access<global::System.IO.FileAccess.Read || access>global::System.IO.FileAccess.ReadWrite)throw new ArgumentOutOfRangeException(nameof(access));
  if(socket.SocketType!=SocketType.Stream || !socket.Connected)throw new IOException("A connected stream socket is required.");
  this.socket=socket;this.ownsSocket=ownsSocket;readable=(access&global::System.IO.FileAccess.Read)!=0;writable=(access&global::System.IO.FileAccess.Write)!=0;
 }
 private void Ready(){if(disposed)throw new ObjectDisposedException(nameof(NetworkStream));}
 public override bool CanRead=>!disposed && readable;
 public override bool CanWrite=>!disposed && writable;
 public override bool CanSeek=>false;
 public override bool CanTimeout=>true;
 public virtual bool DataAvailable {get{Ready();return socket.Available!=0;}}
 // nanoFramework exposes bytes currently available, while CanSeek stays false.
 public override long Length {get{Ready();return socket.Available;}}
 public override long Position {get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
 public override int ReadTimeout {get{Ready();int n=socket.ReceiveTimeout;return n==0?-1:n;}set{Ready();if(value<=0 && value!=-1)throw new ArgumentOutOfRangeException(nameof(value));socket.ReceiveTimeout=value;}}
 public override int WriteTimeout {get{Ready();int n=socket.SendTimeout;return n==0?-1:n;}set{Ready();if(value<=0 && value!=-1)throw new ArgumentOutOfRangeException(nameof(value));socket.SendTimeout=value;}}
 public override int Read(byte[] buffer,int offset,int count){Ready();if(!readable)throw new NotSupportedException();return socket.Receive(buffer,offset,count,SocketFlags.None);}
 public override void Write(byte[] buffer,int offset,int count){
  Ready();if(!writable)throw new NotSupportedException();
  // Validate even a zero-length write without manufacturing a datagram/send.
  if(buffer==null)throw new ArgumentNullException(nameof(buffer));if(offset<0)throw new ArgumentOutOfRangeException(nameof(offset));if(count<0)throw new ArgumentOutOfRangeException(nameof(count));if(offset>buffer.Length || count>buffer.Length-offset)throw new ArgumentException("Invalid buffer range.");
  while(count>0){int sent=socket.Send(buffer,offset,count,SocketFlags.None);if(sent==0)throw new IOException("Socket send made no progress.");offset+=sent;count-=sent;}
 }
 public override void Flush(){Ready();}
 public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
 public override void SetLength(long value)=>throw new NotSupportedException();
 protected override void Dispose(bool disposing){if(closeComplete)return;disposed=true;if(ownsSocket)socket.Dispose();closeComplete=true;}
}
