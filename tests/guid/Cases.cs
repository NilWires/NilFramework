using System;using System.Collections.Generic;using System.Runtime.InteropServices;
namespace GuidTests;
public static class Cases {
 public static int Values(){
  var bytes=new byte[]{0x33,0x22,0x11,0,0x55,0x44,0x77,0x66,0x88,0x99,0xaa,0xbb,0xcc,0xdd,0xee,0xff};var value=new Guid(bytes);
  if(value.ToString()!="00112233-4455-6677-8899-aabbccddeeff")return 1;
  string[] formats={"D","N","B","P","d","n","b","p",null,""};
  foreach(var format in formats)if(Guid.Parse(value.ToString(format))!=value)return 2;
  var table=new Dictionary<Guid,int>();var values=new Guid[20];
  for(int i=0;i<20;i++){for(int j=0;j<16;j++)bytes[j]=unchecked((byte)(i*37+j*19));var item=new Guid(bytes);values[i]=item;table.Add(item,i);GC.Collect();}
  for(int i=0;i<20;i++){Guid item=Guid.Parse(values[i].ToString());if(table[item]!=i||!((object)item).Equals(values[i])||item.GetHashCode()!=values[i].GetHashCode()||item.CompareTo(values[i])!=0)return 3;}
  int errors=0;try{new Guid((byte[])null);}catch(ArgumentNullException){errors++;}try{new Guid(new byte[15]);}catch(ArgumentException){errors++;}try{Guid.Parse((string)null);}catch(ArgumentNullException){errors++;}try{Guid.Parse("bad");}catch(FormatException){errors++;}try{value.ToString("Z");}catch(FormatException){errors++;}
  if(errors!=5||Guid.TryParse("bad",out var failed)||failed!=Guid.Empty)return 4;
  if(!Guid.TryParse(" \u00a0"+value.ToString("D")+"\u3000 ",out var parsed)||parsed!=value)return 5;
  byte[] copy=value.ToByteArray();copy[0]=0;if(value.ToString()[6]!='3')return 6;
  if(!Components())return 7;
  return 255;
 }
 private static bool Components(){
  for(int n=0;n<40;n++){
   uint a=unchecked((uint)(n*982451653)),b=unchecked((uint)(n*7919)),c=unchecked((uint)(n*65521));
   byte d=unchecked((byte)(n*17)),e=unchecked((byte)(n*31)),f=unchecked((byte)(n*47)),g=unchecked((byte)(n*61));
   var signed=new Guid(unchecked((int)a),unchecked((short)b),unchecked((short)c),d,e,f,g,g,f,e,d);
   var unsigned=new Guid(a,(ushort)b,(ushort)c,d,e,f,g,g,f,e,d);
   if(signed!=unsigned || Guid.Parse(signed.ToString())!=unsigned)return false;
   var bytes=signed.ToByteArray();
   if(bytes[0]!=(byte)a || bytes[3]!=(byte)(a>>24) || bytes[4]!=(byte)b || bytes[6]!=(byte)c || bytes[8]!=d || bytes[15]!=d)return false;
   IComparable comparable=signed;GC.Collect();
   if(comparable.CompareTo(unsigned)!=0 || comparable.CompareTo(null)!=1)return false;
   var other=new Guid(a^0x80000000U,(ushort)b,(ushort)c,d,e,f,g,g,f,e,d);
   int first=comparable.CompareTo(other),second=signed.CompareTo(other);
   if((first<0)!=(second<0) || (first>0)!=(second>0))return false;
  }
  int errors=0;try{((IComparable)Guid.Empty).CompareTo("invalid");}catch(ArgumentException){errors++;}
#if !GUID_DESKTOP_ORACLE
  string[] accepted={"00112233-4455-6677-8899-aabbccddeeff","{00112233-4455-6677-8899-AABBCCDDEEFF}"};
  foreach(string text in accepted)if(!Guid.TryParseGuidWithDashes(text,out var result)||result!=Guid.Parse(text))return false;
  string[] rejected={null,"","00112233445566778899aabbccddeeff","(00112233-4455-6677-8899-aabbccddeeff)"," 00112233-4455-6677-8899-aabbccddeeff ","00112233-4455-6677-8899-aabbccddeefz"};
  foreach(string text in rejected)if(Guid.TryParseGuidWithDashes(text,out var result)||result!=Guid.Empty)return false;
#endif
  return errors==1;
 }
 public static int Unavailable(){bool caught=false;try{Guid.NewGuid();}catch(NotSupportedException){caught=true;}return caught?255:1;}
 public static int Generation(){
  if(Initialize()!=0)return 1;Guid prior=Guid.Empty;
  for(int i=0;i<30;i++){var next=Guid.NewGuid();byte[] b=next.ToByteArray();if(b[7]>>4!=4||(b[8]&0xc0)!=0x80||next==prior||next==Guid.Empty||Guid.Parse(next.ToString())!=next)return 2;prior=next;GC.Collect();}
  return 255;
 }
 public static int Failures(){
  if(Contracts()!=0||Initialize()!=0)return 1;int errors=0;
  SetMode(1);try{Guid.NewGuid();}catch(InvalidOperationException){errors++;}
  SetMode(2);try{Guid.NewGuid();}catch(InvalidOperationException){errors++;}
  SetMode(3);try{Guid.NewGuid();}catch(NotSupportedException){errors++;}
  SetMode(0);SetOwner(0);try{Guid.NewGuid();}catch(InvalidOperationException){errors++;}
  SetOwner(1);return errors==4&&Guid.NewGuid()!=Guid.Empty?255:2;
 }
 [DllImport("nilframework",EntryPoint="model_entropy_initialize",CallingConvention=CallingConvention.Cdecl)]static extern int Initialize();
 [DllImport("nilframework",EntryPoint="model_entropy_mode",CallingConvention=CallingConvention.Cdecl)]static extern void SetMode(int value);
 [DllImport("nilframework",EntryPoint="model_entropy_owner",CallingConvention=CallingConvention.Cdecl)]static extern void SetOwner(int value);
 [DllImport("nilframework",EntryPoint="model_entropy_contracts",CallingConvention=CallingConvention.Cdecl)]static extern int Contracts();
}
