using System;
namespace CompositeFormattingTests;
public static class Cases {
 [Flags]enum Bits:byte {A=1,B=2}
 public static int StringOnly()=>string.Format("{0}/{1}","a","b")=="a/b"?255:1;
 public static int IntegerOnly()=>string.Format("{0:X2}",7)=="07"?255:1;
 public static int NativeNumbers(){if(string.Format("{0:D}/{1:D}",(nint)(-17),(nuint)0xFEDCBA98u)!="-17/4275878552")return 1;string negative=string.Format("{0:X}",(nint)(-1));if(negative!=(IntPtr.Size==4?"FFFFFFFF":"FFFFFFFFFFFFFFFF"))return 2;if(string.Format("{0:X16}",(nuint)0xFEDCBA98u)!="00000000FEDCBA98")return 3;return 255;}
 public static int Numbers(){
  if(string.Format("Period {0:F6} | {1:D4} | {2:X8}",0.001000003,12,uint.MaxValue)!="Period 0.001000 | 0012 | FFFFFFFF")return 1;
  if(string.Format("{0:X2}/{1:X4}/{2:D12}",(sbyte)-1,short.MinValue,int.MinValue)!="FF/8000/-002147483648")return 2;
  if(string.Format("{0:X16}/{1:F2}",ulong.MaxValue,long.MinValue)!="FFFFFFFFFFFFFFFF/-9223372036854775808.00")return 3;
  if(string.Format("{0:N0}",ulong.MaxValue)!="18,446,744,073,709,551,615")return 4;
  if(string.Format("{0:F2}/{1:F2}/{2:F2}",0.125,0.375,-0.125)!="0.12/0.38/-0.12")return 5;
  if(string.Format("{0:F2}/{1:N2}/{2:E2}",1.005,12345.5,12.25)!="1.00/12,345.50/1.22E+001")return 6;
  if(string.Format("{0:F2}/{1:F2}",BitConverter.Int64BitsToDouble(long.MinValue),1.005f)!="-0.00/1.00")return 7;
  if(string.Format("{0:F6}/{1:E2}/{2:G}",double.NaN,double.PositiveInfinity,double.NegativeInfinity)!="NaN/Infinity/-Infinity")return 8;
  if(string.Format("{0:F}/{1:X}/{2:D}",Bits.A|Bits.B,Bits.A|Bits.B,Bits.B)!="A, B/03/2")return 9;
  if(string.Format("{0:ignored}/{1:ignored}/{2:ignored}","text",true,'x')!="text/True/x" || string.Format("<{0:F6}>",(object)null)!="<>")return 10;
  if(string.Format("[{0,10:F2}] [{1,-5:X2}]",1.25,7)!="[      1.25] [07   ]")return 11;
  if(string.Format("{0:ignored}/{1:ignored}",new Value(),new Empty())!="custom/")return 12;return 255;
 }
 sealed class Value {public override string ToString()=>"custom";}
 sealed class Empty {public override string ToString()=>null;}
 struct EmptyValue {public override string ToString()=>null;}
 sealed class Throwing {public override string ToString()=>throw new ApplicationException("format-value");}
 static string GenericString<T>(T value)=>value.ToString();
 public static int Layout(){int stage=0;try{
  stage++;if(string.Format("{0} devices found",4)!="4 devices found")return 1;
  stage++;if(string.Format("{0}/{1}/{2}","hello",-17,ulong.MaxValue)!="hello/-17/18446744073709551615")return 2;
  stage++;if(string.Format("{{{0,6}}} [{1,-5}]",7,"x")!="{     7} [x    ]")return 3;
  stage++;if(string.Format("{1}:{0}:{1}",new object[]{new Value(),new Empty()})!=":custom:")return 4;
  stage++;if(string.Format("<{0, 4 }>/{1,-3:}",(object)null,"")!="<    >/   ")return 5;
  stage++;if(string.Format("a{{b}}c",new object[0])!="a{b}c")return 6;
  stage++;if(string.Format("{0:}",long.MinValue)!="-9223372036854775808")return 7;
  stage++;for(int i=0;i<128;i++){string expected=i.ToString()+":"+(127-i).ToString();if(string.Format("{0}:{1}",i,127-i)!=expected)return 8;}
  return 255;}catch(OutOfMemoryException){return 100+stage;}
 }
 public static int Errors(){
  object empty=new Empty();if(empty.ToString()!=null || GenericString(new EmptyValue())!=null || ((object)new EmptyValue()).ToString()!=null)return 3;
  try{string.Format("{0}",new Throwing());return 4;}catch(ApplicationException e){if(e.Message!="format-value")return 5;}
  try{string.Format(null,1);return 1;}catch(ArgumentNullException){}
  try{string.Format("{0}",(object[])null);return 2;}catch(ArgumentNullException){}
  string[] invalid={"{","}","{x}","{1}","{0", "{0,+2}","{0,-}","{0,}","{0 1}","{0:{x}}","{0}}"};
  for(int i=0;i<invalid.Length;i++){try{string.Format(invalid[i],1);return 10+i;}catch(FormatException){}}
  return 255;
 }
 public static int ProfileLimits(){
  try{string.Format("{0:D100}",7);return 1;}catch(FormatException){}
  try{string.Format("{0:c}",TimeSpan.Zero);return 5;}catch(NotSupportedException){}
  try{string.Format("{0:u}",new DateTime(2024,1,1));return 6;}catch(NotSupportedException){}
  try{string.Format("{0,65536}",7);return 2;}catch(NotSupportedException){}
  try{string.Format("{65536}",7);return 3;}catch(NotSupportedException){}
  try{string.Format("{0,65535}x",7);return 4;}catch(NotSupportedException){}catch(OutOfMemoryException){}return 255;
 }
}
