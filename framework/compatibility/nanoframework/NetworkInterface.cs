using System;
using System.Net.Sockets;
using System.Runtime.InteropServices;
namespace System.Net.NetworkInformation;
public enum NetworkInterfaceType { Unknown=1,Ethernet=6,Wireless80211=71,WirelessAP=72 }
public class NetworkInterface {
 private readonly int index;
 protected NetworkInterface(int interfaceIndex){if(interfaceIndex<0)throw new ArgumentOutOfRangeException(nameof(interfaceIndex));index=interfaceIndex;}
 private static int Check(int n){if(n==-6)throw new NotSupportedException("Network interface provider/capability is not installed.");if(n<0)throw new SocketException(-n);return n;}
 private byte[] Read(){var b=new byte[44];Check(NativeRead(index,b));return b;}
 internal static uint U32(byte[] b,int at)=>(uint)b[at]|((uint)b[at+1]<<8)|((uint)b[at+2]<<16)|((uint)b[at+3]<<24);
 private static string Address(byte[] b,int at){var bytes=new byte[4];Array.Copy(b,at,bytes,0,4);return new IPAddress(bytes).ToString();}
 public string IPv4Address=>Address(Read(),20);
 public string IPv4SubnetMask=>Address(Read(),24);
 public string IPv4GatewayAddress=>Address(Read(),28);
 public string[] IPv4DnsAddresses {get{var b=Read();int n=(int)U32(b,40);if(n<0 || n>2)throw new SocketException((int)SocketError.Fault);var result=new string[n];for(int i=0;i<n;i++)result[i]=Address(b,32+i*4);return result;}}
 public NetworkInterfaceType NetworkInterfaceType=>(NetworkInterfaceType)(int)U32(Read(),0);
 internal bool IsUp=>(U32(Read(),4)&1)!=0;
 public bool IsDhcpEnabled=>(U32(Read(),4)&2)!=0;
 public bool IsAutomaticDnsEnabled=>(U32(Read(),4)&4)!=0;
 public uint SpecificConfigId {get=>U32(Read(),8);set=>throw new NotSupportedException("Persistent configuration association belongs to the BSP.");}
 public byte[] PhysicalAddress {get{var b=Read();var result=new byte[6];Array.Copy(b,12,result,0,6);return result;}set{if(value==null)throw new ArgumentNullException(nameof(value));if(value.Length!=6)throw new ArgumentException("Six-byte MAC required.");Check(Configure(index,6,value,6));}}
 public static NetworkInterface[] GetAllNetworkInterfaces(){int n=Check(Count());if(n>4)throw new SocketException((int)SocketError.Fault);var result=new NetworkInterface[n];for(int i=0;i<n;i++)result[i]=new NetworkInterface(i);return result;}
 public static bool GetIsNetworkAvailable(){var all=GetAllNetworkInterfaces();for(int i=0;i<all.Length;i++)if((U32(all[i].Read(),4)&1)!=0)return true;return false;}
 public void EnableDhcp(){Check(Configure(index,1,new byte[0],0));}
 public void ReleaseDhcpLease(){Check(Configure(index,2,new byte[0],0));}
 public void RenewDhcpLease(){Check(Configure(index,3,new byte[0],0));}
 public void EnableAutomaticDns()=>throw new NotSupportedException("Automatic DNS is part of BSP DHCP policy.");
 private static byte[] V4(string value){var ip=IPAddress.Parse(value);if(ip.AddressFamily!=AddressFamily.InterNetwork)throw new ArgumentException("IPv4 required.");return ip.GetAddressBytes();}
 public void EnableStaticIPv4(string ipv4Address,string ipv4SubnetMask,string ipv4GatewayAddress){var bytes=new byte[12];Array.Copy(V4(ipv4Address),0,bytes,0,4);Array.Copy(V4(ipv4SubnetMask),0,bytes,4,4);Array.Copy(V4(ipv4GatewayAddress),0,bytes,8,4);Check(Configure(index,4,bytes,12));}
 public void EnableStaticIPv4Dns(string[] dnsAddresses){if(dnsAddresses==null)throw new ArgumentNullException(nameof(dnsAddresses));if(dnsAddresses.Length<1 || dnsAddresses.Length>2)throw new ArgumentOutOfRangeException(nameof(dnsAddresses));var bytes=new byte[dnsAddresses.Length*4];for(int i=0;i<dnsAddresses.Length;i++)Array.Copy(V4(dnsAddresses[i]),0,bytes,i*4,4);Check(Configure(index,5,bytes,bytes.Length));}
 [DllImport("nilframework",EntryPoint="hex_netif_count",CallingConvention=CallingConvention.Cdecl)]static extern int Count();
 [DllImport("nilframework",EntryPoint="hex_netif_read",CallingConvention=CallingConvention.Cdecl)]static extern int NativeRead(int index,byte[] record);
 [DllImport("nilframework",EntryPoint="hex_netif_configure",CallingConvention=CallingConvention.Cdecl)]static extern int Configure(int index,int operation,byte[] data,int count);
}
