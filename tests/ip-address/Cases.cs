using System;
using System.Net;
namespace IpAddressTests;
public static class Cases {
 private static int Mix(int h,int n)=>unchecked(h*31+n);
 private static int Hash(string text){int h=19;for(int i=0;i<text.Length;i++)h=Mix(h,text[i]);return h;}
 public static int Addresses(){
  string[] values={"0.0.0.0","127.0.0.1","192.168.1.42","255.255.255.255","::","::1","2001:db8::1","1:2:0:0:3:0:0:4","fe80::1%4294967295","::ffff:192.0.2.1","::192.0.2.1","2001:db8::192.0.2.33","ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"};int h=1;
  foreach(string value in values){IPAddress ip=IPAddress.Parse(value);if(!IPAddress.TryParse(value,out IPAddress copy) || !ip.Equals(copy))return 1;
   h=Mix(h,Hash(ip.ToString()));h=Mix(h,(int)ip.AddressFamily);h=Mix(h,IPAddress.IsLoopback(ip)?1:0);
   byte[] bytes=ip.GetAddressBytes();for(int i=0;i<bytes.Length;i++)h=Mix(h,bytes[i]);var from=bytes.Length==16?new IPAddress(bytes,ip.ScopeId):new IPAddress(bytes);if(!from.Equals(ip))return 2;
   bytes[0]^=255;if(!from.Equals(ip))return 3;
  }
  h=Mix(h,Hash(new IPAddress(0x0100007f).ToString()));h=Mix(h,IPAddress.IsLoopback(new IPAddress(new byte[]{127,99,3,2}))?1:0);
  return h;
 }
 public static int Endpoints(){int h=0;
  foreach(string value in new string[]{"0.0.0.0","192.0.2.1","fe80::1%7","2001:db8::1234"})foreach(int port in new int[]{0,7,80,443,65535}){
   var endpoint=new IPEndPoint(IPAddress.Parse(value),port);var bytes=endpoint.Serialize();var copy=(IPEndPoint)endpoint.Create(bytes);if(!copy.Equals(endpoint))return 1;
   h=Mix(h,Hash(copy.ToString()));h=Mix(h,bytes.Size);h=Mix(h,(int)bytes.Family);for(int i=0;i<bytes.Size;i++)h=Mix(h,bytes[i]);
  }return h;
 }
 public static int RoundTrips(){uint state=12345;int h=0;
  for(int n=0;n<64;n++){
   byte[] bytes=new byte[n%3==0?4:16];for(int i=0;i<bytes.Length;i++){state=unchecked(state*1664525+1013904223);bytes[i]=(byte)(state>>24);}
   if(bytes.Length==16 && n%4==0)for(int i=2;i<12;i++)bytes[i]=0;
   if(bytes.Length==16 && n%7==0){for(int i=0;i<10;i++)bytes[i]=0;bytes[10]=bytes[11]=255;}
   IPAddress ip=bytes.Length==16?new IPAddress(bytes,n%5==0?7:0):new IPAddress(bytes);string text=ip.ToString();IPAddress copy=IPAddress.Parse(text);if(!copy.Equals(ip))return 1;
   h=Mix(h,Hash(text));h=Mix(h,ip.IsIPv6LinkLocal?1:0);h=Mix(h,ip.IsIPv6Multicast?1:0);h=Mix(h,ip.IsIPv4MappedToIPv6?1:0);
  }
  h=Mix(h,IPAddress.IsLoopback(IPAddress.Parse("::ffff:127.0.0.1"))?1:0);return h;
 }
#if IP_PROFILE
 public static int Compact(){
  if(IPAddress.TryParse("fe80::1%4294967296",out IPAddress result) || result!=null)return 1;
  if(IPAddress.TryParse("1.2.3",out result) || result!=null)return 2;
  if(IPAddress.TryParse("0x7f000001",out result) || result!=null)return 3;
  if(IPAddress.TryParse(null,out result) || result!=null)return 4;
  var a=IPAddress.Parse("fe80::1%7");try{a.ScopeId=-1;return 5;}catch(ArgumentOutOfRangeException){}
  if(a.ScopeId!=7)return 6;return 255;
 }
#endif
 public static int Errors(){int bits=0;
  foreach(string text in new string[]{"","1.2.3.256","1.2.3.-1","1.2.3.4.",":::","1::2::3","fffff::","1:2:3:4:5:6:7::8"})if(IPAddress.TryParse(text,out IPAddress result) || result!=null)return 1;
  try{IPAddress.Parse((string)null);return 2;}catch(ArgumentNullException){bits|=1;}
  try{new IPAddress(new byte[5]);return 3;}catch(ArgumentException){bits|=2;}
  try{new IPAddress(-1L);return 4;}catch(ArgumentOutOfRangeException){bits|=4;}
  try{new IPEndPoint(IPAddress.Any,-1);return 5;}catch(ArgumentOutOfRangeException){bits|=8;}
  try{new IPEndPoint((IPAddress)null,1);return 6;}catch(ArgumentNullException){bits|=16;}
  var ep=new IPEndPoint(IPAddress.Any,80);try{ep.Create(new SocketAddress(System.Net.Sockets.AddressFamily.InterNetwork,4));return 7;}catch(ArgumentException){bits|=32;}
  try{IPAddress.Parse("bad");return 8;}catch(FormatException){bits|=64;}
  if(IPAddress.IsLoopback(IPAddress.Loopback) && !IPAddress.IsLoopback(IPAddress.Any))bits|=128;return bits;
 }
}
