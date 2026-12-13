using System;
namespace RadixTests;
public static class Cases {
 public static int Values(){uint hash=2166136261;
  if(Convert.ToChar(65535)!='\uffff' || Convert.ToDouble(null)!=0 || Convert.ToDouble("1.25")!=1.25 || Convert.ToSingle(null)!=0 || Convert.ToSingle("-2.5")!=-2.5f)return -10;
  byte[] decoded=Convert.FromBase64CharArray(new[]{'!','Y','W','I','=','!'},1,4);if(decoded.Length!=2 || decoded[0]!=97 || decoded[1]!=98)return -11;
  string[] texts={null,"","0","-0","+0","1","-1","+1","01010101","0xFF","0XfF","+0x80","-0xff","7fffffffffffffff","8000000000000000","ffffffffffffffff","10000000000000000","9223372036854775807","9223372036854775808","-9223372036854775808","-9223372036854775809","18446744073709551615"," 1","1 ","1\0","+","-","0x","+0x","g","2","8","1111111111111111111111111111111111111111111111111111111111111111"};
  int[] bases={2,8,10,16,0,3,-1};
  string[] overflowSuffixes={"100000000g","fffffffffG","4294967296x","2147483648x","-2147483649x","10000000000000000g"};
  foreach(string text in overflowSuffixes)foreach(int b in bases){uint n;try{n=unchecked((uint)Convert.ToInt32(text,b));hash=unchecked((hash^n)*16777619);continue;}catch(ArgumentOutOfRangeException){n=1;}catch(ArgumentException){n=2;}catch(FormatException){n=3;}catch(OverflowException){n=4;}hash=unchecked((hash^n)*16777619);}
  foreach(int b in bases)foreach(string text in texts){ulong n;try{n=unchecked((ulong)Convert.ToInt64(text,b));hash=unchecked((hash^(uint)n)*16777619);hash=unchecked((hash^(uint)(n>>32))*16777619);continue;}catch(ArgumentOutOfRangeException){n=1;}catch(ArgumentException){n=2;}catch(FormatException){n=3;}catch(OverflowException){n=4;}hash=unchecked((hash^(uint)n)*16777619);GC.Collect();}
  foreach(int b in bases)foreach(string text in texts){uint n;try{n=unchecked((uint)Convert.ToInt32(text,b));hash=unchecked((hash^n)*16777619);continue;}catch(ArgumentOutOfRangeException){n=1;}catch(ArgumentException){n=2;}catch(FormatException){n=3;}catch(OverflowException){n=4;}hash=unchecked((hash^n)*16777619);GC.Collect();}
  string[] decimals={null,"","0"," 42 ","-2147483648","2147483647","2147483648","-2147483649","9223372036854775807","-9223372036854775808","9223372036854775808","1.0","+","0xFF"};
  foreach(string text in decimals)for(int width=0;width<2;width++){ulong n;try{n=unchecked((ulong)(width==0?Convert.ToInt32(text):Convert.ToInt64(text)));hash=unchecked((hash^(uint)n)*16777619);hash=unchecked((hash^(uint)(n>>32))*16777619);continue;}catch(FormatException){n=3;}catch(OverflowException){n=4;}hash=unchecked((hash^(uint)n)*16777619);GC.Collect();}
  return unchecked((int)hash);
 }
 public static int SByteRadix()=>Narrow(0);
 public static int ByteRadix()=>Narrow(1);
 public static int Int16Radix()=>Narrow(2);
 public static int UInt16Radix()=>Narrow(3);
 public static int UInt32Radix()=>Narrow(4);
 public static int UInt64Radix()=>Narrow(5);
 private static int Narrow(int width){uint hash=2166136261;int[] bases={2,8,10,16,0,3,-1};
  string[] narrow={null,"","0","-0","-1","+1","7f","80","ff","100","7fff","8000","ffff","10000","127","128","255","256","-128","-129","32767","32768","65535","65536","-32768","-32769","256x","-129x","-32769x","ffffffffg","18446744073709551615","18446744073709551616","-18446744073709551615","0xFF","+0xFF"," 1","1 ","+","-"};
  foreach(int b in bases)foreach(string text in narrow){
   ulong n;try{
    switch(width){case 0:n=unchecked((ulong)Convert.ToSByte(text,b));break;case 1:n=Convert.ToByte(text,b);break;case 2:n=unchecked((ulong)Convert.ToInt16(text,b));break;case 3:n=Convert.ToUInt16(text,b);break;case 4:n=Convert.ToUInt32(text,b);break;default:n=Convert.ToUInt64(text,b);break;}
    hash=unchecked((hash^(uint)n)*16777619);hash=unchecked((hash^(uint)(n>>32))*16777619);continue;
   }catch(ArgumentOutOfRangeException){n=1;}catch(ArgumentException){n=2;}catch(FormatException){n=3;}catch(OverflowException){n=4;}
   hash=unchecked((hash^(uint)n)*16777619);GC.Collect();
  }
  return unchecked((int)hash);
 }

}
