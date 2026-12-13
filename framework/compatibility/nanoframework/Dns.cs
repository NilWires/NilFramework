using System;
using System.Text;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NilFramework.Scheduling;
namespace System.Net;
public class IPHostEntry {
 public string HostName {get;set;}=string.Empty;
 public IPAddress[] AddressList {get;set;}=new IPAddress[0];
 public string[] Aliases {get;set;}=new string[0];
}
public static class Dns {
 public static IPHostEntry GetHostEntry(string hostNameOrAddress){
  if(hostNameOrAddress==null)throw new ArgumentNullException(nameof(hostNameOrAddress));
  if(hostNameOrAddress.Length==0){
   var interfaces=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
   var local=new IPAddress[interfaces.Length];
   for(int i=0;i<interfaces.Length;i++)local[i]=IPAddress.Parse(interfaces[i].IPv4Address);
   return new IPHostEntry{HostName=string.Empty,AddressList=local};
  }
  IPAddress[] addresses;
  if(IPAddress.TryParse(hostNameOrAddress,out IPAddress parsed))addresses=new IPAddress[]{parsed};
  else {
   for(int i=0;i<hostNameOrAddress.Length;i++)if(hostNameOrAddress[i]=='\0')throw new ArgumentException("NUL in host name.",nameof(hostNameOrAddress));
   byte[] host=new UTF8Encoding(false,true).GetBytes(hostNameOrAddress);if(host.Length>253)throw new ArgumentOutOfRangeException(nameof(hostNameOrAddress));
   var records=new byte[192];int count=Lookup(host,records);if(count==-6)throw new NotSupportedException("No DNS provider installed.");if(count<0)throw new SocketException(-count);if(count<1 || count>8)throw new SocketException((int)SocketError.Fault);
   addresses=new IPAddress[count];
   for(int i=0;i<count;i++){int offset=i*24;uint family=U32(records,offset),scope=U32(records,offset+4);if((family!=2 && family!=23) || (family==2 && scope!=0))throw new SocketException((int)SocketError.Fault);var bytes=new byte[family==2?4:16];Array.Copy(records,offset+8,bytes,0,bytes.Length);addresses[i]=family==2?new IPAddress(bytes):new IPAddress(bytes,scope);}
  }
  return new IPHostEntry{HostName=hostNameOrAddress,AddressList=addresses};
 }
 // While the resolver waits for its servers, timers and events of the application keep working.
 // Inside a scheduler callback, with a provider that cannot look up without waiting, or while
 // an abandoned lookup is still running, the wait stays in the native call.
 static int Lookup(byte[] host,byte[] records){
  int started=Scheduler.IsPumping?-6:Begin(host,host.Length);
  if(started==-6)return Resolve(host,host.Length,records,8);
  if(started<0)return started;
  int wait=0;
  while(true){
   int count=Poll(records,8,wait);if(count!=-10035)return count;
   // The provider's short wait is the idle sleep; it ends early when the answer is there.
   wait=Scheduler.RunOnce()!=0?0:1;
  }
 }
 private static uint U32(byte[] b,int offset)=>(uint)b[offset]|((uint)b[offset+1]<<8)|((uint)b[offset+2]<<16)|((uint)b[offset+3]<<24);
 public static IPAddress[] GetHostAddresses(string hostNameOrAddress)=>GetHostEntry(hostNameOrAddress).AddressList;
 [DllImport("nilframework",EntryPoint="hex_dns_resolve_begin",CallingConvention=CallingConvention.Cdecl)]static extern int Begin(byte[] host,int count);
 [DllImport("nilframework",EntryPoint="hex_dns_resolve_poll",CallingConvention=CallingConvention.Cdecl)]static extern int Poll(byte[] records,int capacity,int waitMilliseconds);
 [DllImport("nilframework",EntryPoint="hex_dns_resolve",CallingConvention=CallingConvention.Cdecl)]static extern int Resolve(byte[] host,int count,byte[] records,int capacity);
}
