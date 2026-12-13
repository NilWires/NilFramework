using System;
using System.Net.Sockets;
namespace System.Net;
public class IPAddress {
 private readonly byte[] bytes;
 private uint scope;
 public static readonly IPAddress Any=new IPAddress(0);
 public static readonly IPAddress None=new IPAddress(uint.MaxValue);
 public static readonly IPAddress Broadcast=None;
 public static readonly IPAddress Loopback=new IPAddress(new byte[]{127,0,0,1});
 public static readonly IPAddress IPv6Any=new IPAddress(new byte[16]);
 public static readonly IPAddress IPv6Loopback=new IPAddress(new byte[]{0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,1});
 public IPAddress(long newAddress){if(newAddress<0 || newAddress>uint.MaxValue)throw new ArgumentOutOfRangeException(nameof(newAddress));bytes=new byte[4];for(int i=0;i<4;i++)bytes[i]=(byte)(newAddress>>(i*8));}
 public IPAddress(byte[] address){if(address==null)throw new ArgumentNullException(nameof(address));if(address.Length!=4 && address.Length!=16)throw new ArgumentException("Invalid address length.",nameof(address));bytes=new byte[address.Length];Array.Copy(address,bytes,address.Length);}
 public IPAddress(byte[] address,long scopeid):this(address){if(bytes.Length!=16)throw new ArgumentException("IPv6 address required.");ScopeId=scopeid;}
 public AddressFamily AddressFamily=>bytes.Length==4?AddressFamily.InterNetwork:AddressFamily.InterNetworkV6;
 public long ScopeId {get{if(bytes.Length!=16)throw new NotSupportedException("Scope is IPv6 only.");return scope;}set{if(bytes.Length!=16)throw new NotSupportedException("Scope is IPv6 only.");if(value<0 || value>uint.MaxValue)throw new ArgumentOutOfRangeException(nameof(value));scope=(uint)value;}}
 public byte[] GetAddressBytes(){var result=new byte[bytes.Length];Array.Copy(bytes,result,bytes.Length);return result;}
 public static IPAddress GetDefaultLocalAddress(){var all=NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();for(int i=0;i<all.Length;i++){var value=Parse(all[i].IPv4Address);if(!value.Equals(Any))return value;}return Any;}
 public bool IsIPv6Multicast=>bytes.Length==16 && bytes[0]==255;
 public bool IsIPv6LinkLocal=>bytes.Length==16 && bytes[0]==254 && (bytes[1]&192)==128;
 public bool IsIPv6SiteLocal=>bytes.Length==16 && bytes[0]==254 && (bytes[1]&192)==192;
 public bool IsIPv6Teredo=>bytes.Length==16 && bytes[0]==32 && bytes[1]==1 && bytes[2]==0 && bytes[3]==0;
 public bool IsIPv4MappedToIPv6 {get{if(bytes.Length!=16)return false;for(int i=0;i<10;i++)if(bytes[i]!=0)return false;return bytes[10]==255 && bytes[11]==255;}}
 public static bool IsLoopback(IPAddress address){if(address==null)throw new ArgumentNullException(nameof(address));return address.bytes.Length==4?address.bytes[0]==127:address.IsIPv4MappedToIPv6?address.bytes[12]==127:address.Equals(IPv6Loopback);}
 public override bool Equals(object other){if(other is not IPAddress address || bytes.Length!=address.bytes.Length || scope!=address.scope)return false;for(int i=0;i<bytes.Length;i++)if(bytes[i]!=address.bytes[i])return false;return true;}
 public override int GetHashCode(){int h=(int)scope;for(int i=0;i<bytes.Length;i++)h=unchecked(h*31+bytes[i]);return h;}
 private static int Digit(char c)=>c>='0' && c<='9'?c-'0':c>='a' && c<='f'?c-'a'+10:c>='A' && c<='F'?c-'A'+10:-1;
 private static bool V4(string text,int start,int end,byte[] result,int offset){
  for(int part=0;part<4;part++){int n=0,digits=0;while(start<end && text[start]!='.'){char c=text[start++];if(c<'0' || c>'9' || digits==3)return false;n=n*10+c-'0';digits++;}if(digits==0 || n>255)return false;result[offset+part]=(byte)n;
   if(part<3){if(start>=end || text[start++]!='.')return false;}else if(start!=end)return false;
  }return true;
 }
 public static bool TryParse(string ipString,out IPAddress address){
  address=null;if(ipString==null || ipString.Length==0 || ipString.Length>64)return false;
  int end=ipString.Length,zone=-1;bool colon=false;
  for(int i=0;i<end;i++){if(ipString[i]==':')colon=true;if(ipString[i]=='%'){if(zone>=0)return false;zone=i;}}
  if(!colon){if(zone>=0)return false;var v4=new byte[4];if(!V4(ipString,0,end,v4,0))return false;address=new IPAddress(v4);return true;}
  uint id=0;if(zone>=0){if(zone==end-1)return false;for(int i=zone+1;i<end;i++){int d=ipString[i]-'0';if(d<0 || d>9 || id>(uint.MaxValue-(uint)d)/10)return false;id=id*10+(uint)d;}end=zone;}
  var words=new int[8];int used=0,compression=-1,pos=0;
  if(ipString[0]==':'){if(end<2 || ipString[1]!=':')return false;compression=0;pos=2;}
  while(pos<end){
   if(used==8)return false;int begin=pos,n=0,digits=0;bool dotted=false;
   while(pos<end && ipString[pos]!=':'){if(ipString[pos]=='.'){dotted=true;break;}int d=Digit(ipString[pos]);if(d<0 || digits==4)return false;n=(n<<4)|d;digits++;pos++;}
   if(dotted){if(used>6)return false;var tail=new byte[4];if(!V4(ipString,begin,end,tail,0))return false;words[used++]=(tail[0]<<8)|tail[1];words[used++]=(tail[2]<<8)|tail[3];pos=end;break;}
   if(digits==0)return false;words[used++]=n;if(pos==end)break;
   pos++;if(pos==end)return false;
   if(ipString[pos]==':'){if(compression>=0)return false;compression=used;pos++;}
  }
  if(compression<0){if(used!=8)return false;}else{if(used>=8)return false;int missing=8-used;for(int i=used-1;i>=compression;i--)words[i+missing]=words[i];for(int i=compression;i<compression+missing;i++)words[i]=0;}
  var v6=new byte[16];for(int i=0;i<8;i++){v6[i*2]=(byte)(words[i]>>8);v6[i*2+1]=(byte)words[i];}address=new IPAddress(v6,id);return true;
 }
 public static IPAddress Parse(string ipString){if(ipString==null)throw new ArgumentNullException(nameof(ipString));if(!TryParse(ipString,out IPAddress result))throw new FormatException("Invalid IP address.");return result;}
 private static void Decimal(char[] buffer,ref int at,uint value){uint divisor=1;while(value/divisor>=10)divisor*=10;do{buffer[at++]=(char)('0'+value/divisor);value%=divisor;divisor/=10;}while(divisor!=0);}
 private void V4Text(char[] buffer,ref int at,int offset){for(int i=offset;i<offset+4;i++){if(i!=offset)buffer[at++]='.';Decimal(buffer,ref at,bytes[i]);}}
 public override string ToString(){
  var text=new char[bytes.Length==4?15:64];int at=0;
  if(bytes.Length==4){V4Text(text,ref at,0);return new string(text,0,at);}
  bool mapped=true;for(int i=0;i<10;i++)if(bytes[i]!=0)mapped=false;
  mapped=mapped && bytes[10]==255 && bytes[11]==255;
  bool compatible=true;for(int i=0;i<12;i++)if(bytes[i]!=0)compatible=false;compatible=compatible && (bytes[12]!=0 || bytes[13]!=0);
  if(mapped){text[at++]=':';text[at++]=':';text[at++]='f';text[at++]='f';text[at++]='f';text[at++]='f';text[at++]=':';V4Text(text,ref at,12);}
  else if(compatible){text[at++]=':';text[at++]=':';V4Text(text,ref at,12);}
  else {
   int best=-1,bestLength=1;
   for(int i=0;i<8;){if(bytes[i*2]!=0 || bytes[i*2+1]!=0){i++;continue;}int begin=i;while(i<8 && bytes[i*2]==0 && bytes[i*2+1]==0)i++;if(i-begin>bestLength){best=begin;bestLength=i-begin;}}
   for(int i=0;i<8;){if(i==best){text[at++]=':';text[at++]=':';i+=bestLength;continue;}if(at>0 && text[at-1]!=':')text[at++]=':';
    int value=(bytes[i*2]<<8)|bytes[i*2+1];bool leading=true;for(int shift=12;shift>=0;shift-=4){int d=(value>>shift)&15;if(d==0 && leading && shift>0)continue;leading=false;text[at++]="0123456789abcdef"[d];}i++;
   }
  }
  if(scope!=0){text[at++]='%';Decimal(text,ref at,scope);}return new string(text,0,at);
 }
}
