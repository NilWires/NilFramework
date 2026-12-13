using System;
namespace BitConverterTests;
public static class Cases {
 public static int Integers(){
  if(!BitConverter.IsLittleEndian)return 1;
  ulong[] values={0,1,0x8000000000000000UL,ulong.MaxValue,0xFEDCBA9876543210UL};
  foreach(ulong v in values){var bytes=BitConverter.GetBytes(v);var padded=new byte[10];Array.Copy(bytes,0,padded,1,8);if(BitConverter.ToUInt64(padded,1)!=v || BitConverter.ToInt64(padded,1)!=unchecked((long)v))return 2;}
  if(BitConverter.ToInt16(BitConverter.GetBytes(short.MinValue),0)!=short.MinValue || BitConverter.ToUInt16(BitConverter.GetBytes(ushort.MaxValue),0)!=ushort.MaxValue)return 3;
  if(BitConverter.ToInt32(BitConverter.GetBytes(int.MinValue),0)!=int.MinValue || BitConverter.ToUInt32(BitConverter.GetBytes(uint.MaxValue),0)!=uint.MaxValue)return 4;
  if(!BitConverter.ToBoolean(new byte[]{2},0) || BitConverter.ToBoolean(BitConverter.GetBytes(false),0) || BitConverter.ToChar(BitConverter.GetBytes('\uFFFF'),0)!='\uFFFF')return 5;
  if(BitConverter.ToString(BitConverter.GetBytes(0x12345678))!="78-56-34-12")return 6;return 255;
 }
 public static int Floating(){
  long[] doubles={0,long.MinValue,0x3FF0000000000000L,0x7FF0000000000000L,0x7FF8123456789ABCL,1,-1};
  foreach(long bits in doubles){double value=BitConverter.Int64BitsToDouble(bits);if(BitConverter.DoubleToInt64Bits(value)!=bits || BitConverter.DoubleToInt64Bits(BitConverter.ToDouble(BitConverter.GetBytes(value),0))!=bits)return 1;}
  int[] singles={0,int.MinValue,0x3F800000,0x7F800000,0x7FC12345,1,-1};
  foreach(int bits in singles){float value=BitConverter.Int32BitsToSingle(bits);if(BitConverter.SingleToInt32Bits(value)!=bits || BitConverter.SingleToInt32Bits(BitConverter.ToSingle(BitConverter.GetBytes(value),0))!=bits)return 2;}return 255;
 }
 delegate long DoubleBits(double value);delegate double FromDoubleBits(long value);
 delegate int SingleBits(float value);delegate float FromSingleBits(int value);
 public static int Delegates(){DoubleBits d=BitConverter.DoubleToInt64Bits;FromDoubleBits rd=BitConverter.Int64BitsToDouble;SingleBits s=BitConverter.SingleToInt32Bits;FromSingleBits rs=BitConverter.Int32BitsToSingle;if(d(rd(long.MinValue))!=long.MinValue || s(rs(int.MinValue))!=int.MinValue)return 1;return 255;}
 public static int Errors(){int checks=0;try{BitConverter.ToInt32(null,0);}catch(ArgumentNullException){checks++;}try{BitConverter.ToInt32(new byte[4],-1);}catch(ArgumentOutOfRangeException){checks++;}try{BitConverter.ToInt32(new byte[4],4);}catch(ArgumentOutOfRangeException){checks++;}try{BitConverter.ToInt32(new byte[4],1);}catch(ArgumentException){checks++;}try{BitConverter.ToInt16(new byte[0],0);}catch(ArgumentOutOfRangeException){checks++;}return checks==5?255:checks;}
}
