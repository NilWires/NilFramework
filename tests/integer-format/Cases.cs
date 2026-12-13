using System;
namespace IntegerFormatTests;
public static class Cases {
 enum Sample {One=1}
 struct Pair {public short A;public short B;}
 static string Generic<T>(T value,string format){var handler=new System.Runtime.CompilerServices.DefaultInterpolatedStringHandler(0,1);handler.AppendFormatted<T>(value,format);return handler.ToStringAndClear();}
 static uint Text(uint h,string s){foreach(char c in s)h=unchecked((h^c)*16777619);return unchecked((h^0xffffffff)*16777619);}
 public static int Values(){uint h=2166136261;
  long[] numbers={long.MinValue,long.MinValue+1,-4294967296,-2147483648,-1000,-1,0,1,15,16,999,1000,2147483647,4294967295,long.MaxValue};
  string[] formats={null,"","G","G0","D","D0","D25","X","x","X0","X2","x25","N","N0","N3","F","F0","F3"};
  foreach(long n in numbers)foreach(string f in formats){h=Text(h,n.ToString(f));h=Text(h,unchecked((ulong)n).ToString(f));h=Text(h,unchecked((int)n).ToString(f));h=Text(h,unchecked((uint)n).ToString(f));GC.Collect();}return unchecked((int)h);
 }
 public static int Floating(){uint h=2166136261;double[] values={-0.0,0.0,-1234567.875,1234567.875,999.995,999999999.5,1e-12,1e30,double.NaN,double.PositiveInfinity,double.NegativeInfinity};foreach(double n in values)foreach(string f in new[]{"N","N0","N3","n6"}){h=Text(h,n.ToString(f));h=Text(h,((float)n).ToString(f));GC.Collect();}return unchecked((int)h);}
 public static int Errors(){int n=0;foreach(string f in new[]{"Q","Q2","X9999999999","D9999999999"})try{int v=1;v.ToString(f);}catch(FormatException){n++;}return n==4?255:1;}
 public static int Narrow(){uint h=2166136261;long[] values={long.MinValue,-32768,-129,-128,-1,0,1,127,128,255,256,32767,32768,65535,65536,long.MaxValue};foreach(long n in values)foreach(string f in new[]{"X","x2","X8","D5","N","N0","F3"}){h=Text(h,unchecked((byte)n).ToString(f));h=Text(h,unchecked((sbyte)n).ToString(f));h=Text(h,unchecked((short)n).ToString(f));h=Text(h,unchecked((ushort)n).ToString(f));GC.Collect();}byte[] bytes={0x21,0x81,0xfe};ref byte alias=ref bytes[1];h=Text(h,alias.ToString("X2"));var pair=new Pair{A=-1234,B=32767};h=Text(h,pair.A.ToString("X4"));return unchecked((int)h);}
 public static int Interpolation(){uint h=2166136261;h=Text(h,Generic((byte)0x81,"X2"));h=Text(h,Generic((sbyte)-1,"X"));h=Text(h,Generic(short.MinValue,"X4"));h=Text(h,Generic(ushort.MaxValue,"D"));h=Text(h,Generic(int.MinValue,"N0"));h=Text(h,Generic(uint.MaxValue,"X"));h=Text(h,Generic(long.MinValue,"D"));h=Text(h,Generic(ulong.MaxValue,"X"));h=Text(h,Generic(1.25f,"F2"));h=Text(h,Generic(1.25,"F2"));h=Text(h,Generic(Sample.One,"X"));byte[] bytes={0x23,0xa9,0xef};h=Text(h,$"{bytes[1]:X2} {bytes[2]:X2} {123456:N0}");GC.Collect();return unchecked((int)h);}
}
