using System;
namespace System.Net.Sockets {
 public enum AddressFamily { Unknown=-1,Unspecified=0,InterNetwork=2,InterNetworkV6=23 }
}
namespace System.Net {
 public class SocketAddress {
  private readonly byte[] data;
  public SocketAddress(Sockets.AddressFamily family):this(family,32){}
  public SocketAddress(Sockets.AddressFamily family,int size){if(size<2 || size>128)throw new ArgumentOutOfRangeException(nameof(size));data=new byte[size];data[0]=(byte)(int)family;data[1]=(byte)((int)family>>8);}
  public Sockets.AddressFamily Family=>(Sockets.AddressFamily)(data[0]|(data[1]<<8));
  public int Size=>data.Length;
  public byte this[int offset]{get=>data[offset];set=>data[offset]=value;}
  public override bool Equals(object other){if(other is not SocketAddress a || data.Length!=a.data.Length)return false;for(int i=0;i<data.Length;i++)if(data[i]!=a.data[i])return false;return true;}
  public override int GetHashCode(){int h=0;for(int i=0;i<data.Length;i++)h=unchecked(h*31+data[i]);return h;}
 }
 public abstract class EndPoint {
  public virtual Sockets.AddressFamily AddressFamily=>throw new NotSupportedException();
  public virtual SocketAddress Serialize()=>throw new NotSupportedException();
  public virtual EndPoint Create(SocketAddress socketAddress)=>throw new NotSupportedException();
 }
 public class IPEndPoint : EndPoint {
  public const int MinPort=0,MaxPort=65535;
  private IPAddress address;private int port;
  public IPEndPoint(long address,int port):this(new IPAddress(address),port){}
  public IPEndPoint(IPAddress address,int port){Address=address;Port=port;}
  public IPAddress Address {get=>address;set{if(value==null)throw new ArgumentNullException(nameof(value));address=value;}}
  public int Port {get=>port;set{if(value<MinPort || value>MaxPort)throw new ArgumentOutOfRangeException(nameof(value));port=value;}}
  public override Sockets.AddressFamily AddressFamily=>address.AddressFamily;
  public override string ToString()=>AddressFamily==Sockets.AddressFamily.InterNetworkV6?"["+address.ToString()+"]:"+port.ToString():address.ToString()+":"+port.ToString();
  public override bool Equals(object other)=>other is IPEndPoint endpoint && port==endpoint.port && address.Equals(endpoint.address);
  public override int GetHashCode()=>address.GetHashCode()^port;
  public override SocketAddress Serialize(){bool v6=AddressFamily==Sockets.AddressFamily.InterNetworkV6;var result=new SocketAddress(AddressFamily,v6?28:16);result[2]=(byte)(port>>8);result[3]=(byte)port;var bytes=address.GetAddressBytes();int start=v6?8:4;for(int i=0;i<bytes.Length;i++)result[start+i]=bytes[i];if(v6){long scope=address.ScopeId;for(int i=0;i<4;i++)result[24+i]=(byte)(scope>>(i*8));}return result;}
  public override EndPoint Create(SocketAddress socketAddress){if(socketAddress==null)throw new ArgumentNullException(nameof(socketAddress));var family=socketAddress.Family;if(family!=Sockets.AddressFamily.InterNetwork && family!=Sockets.AddressFamily.InterNetworkV6)throw new ArgumentException("Invalid address family.");bool v6=family==Sockets.AddressFamily.InterNetworkV6;if(socketAddress.Size<(v6?28:16))throw new ArgumentException("Invalid socket address size.");var bytes=new byte[v6?16:4];int start=v6?8:4;for(int i=0;i<bytes.Length;i++)bytes[i]=socketAddress[start+i];IPAddress ip;if(v6){uint scope=0;for(int i=0;i<4;i++)scope|=(uint)socketAddress[24+i]<<(i*8);ip=new IPAddress(bytes,scope);}else ip=new IPAddress(bytes);return new IPEndPoint(ip,(socketAddress[2]<<8)|socketAddress[3]);}
 }
}
