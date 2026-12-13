using System.Runtime.InteropServices;
namespace System;
public static class BitConverter {
 // All selected target ABIs are little endian (ARM32, RV32 and host64).
 public static bool IsLittleEndian=>true;
 private static byte[] Bytes(ulong value,int size){var result=new byte[size];for(int i=0;i<size;i++)result[i]=unchecked((byte)(value>>(8*i)));return result;}
 private static ulong Read(byte[] value,int start,int size){if(value==null)throw new ArgumentNullException(nameof(value));if(start<0 || start>=value.Length)throw new ArgumentOutOfRangeException("startIndex");if(size>value.Length-start)throw new ArgumentException("Not enough bytes.");ulong result=0;for(int i=0;i<size;i++)result|=(ulong)value[start+i]<<(8*i);return result;}
 public static byte[] GetBytes(bool value)=>Bytes(value?1UL:0UL,1);public static byte[] GetBytes(char value)=>Bytes(value,2);
 public static byte[] GetBytes(short value)=>Bytes(unchecked((ulong)value),2);public static byte[] GetBytes(ushort value)=>Bytes(value,2);
 public static byte[] GetBytes(int value)=>Bytes(unchecked((ulong)value),4);public static byte[] GetBytes(uint value)=>Bytes(value,4);
 public static byte[] GetBytes(long value)=>Bytes(unchecked((ulong)value),8);public static byte[] GetBytes(ulong value)=>Bytes(value,8);
 public static byte[] GetBytes(float value)=>GetBytes(SingleToInt32Bits(value));public static byte[] GetBytes(double value)=>GetBytes(DoubleToInt64Bits(value));
 public static bool ToBoolean(byte[] value,int startIndex)=>Read(value,startIndex,1)!=0;public static char ToChar(byte[] value,int startIndex)=>(char)Read(value,startIndex,2);
 public static short ToInt16(byte[] value,int startIndex)=>unchecked((short)Read(value,startIndex,2));public static ushort ToUInt16(byte[] value,int startIndex)=>(ushort)Read(value,startIndex,2);
 public static int ToInt32(byte[] value,int startIndex)=>unchecked((int)Read(value,startIndex,4));public static uint ToUInt32(byte[] value,int startIndex)=>(uint)Read(value,startIndex,4);
 public static long ToInt64(byte[] value,int startIndex)=>unchecked((long)Read(value,startIndex,8));public static ulong ToUInt64(byte[] value,int startIndex)=>Read(value,startIndex,8);
 public static float ToSingle(byte[] value,int startIndex)=>Int32BitsToSingle(ToInt32(value,startIndex));public static double ToDouble(byte[] value,int startIndex)=>Int64BitsToDouble(ToInt64(value,startIndex));
 public static string ToString(byte[] value)=>NilFramework.CompilerServices.ByteFormatting.ToString(value);public static string ToString(byte[] value,int startIndex)=>NilFramework.CompilerServices.ByteFormatting.ToString(value,startIndex);public static string ToString(byte[] value,int startIndex,int length)=>NilFramework.CompilerServices.ByteFormatting.ToString(value,startIndex,length);
 // Direct calls lower to the existing LLVM bitcast intrinsic. These real C
 // fallbacks also support managed delegates/native exports of these methods.
 public static long DoubleToInt64Bits(double value)=>DoubleBits(value);public static double Int64BitsToDouble(long value)=>DoubleFromBits(value);
 public static int SingleToInt32Bits(float value)=>SingleBits(value);public static float Int32BitsToSingle(int value)=>SingleFromBits(value);
 public static ulong DoubleToUInt64Bits(double value)=>unchecked((ulong)DoubleToInt64Bits(value));public static double UInt64BitsToDouble(ulong value)=>Int64BitsToDouble(unchecked((long)value));
 public static uint SingleToUInt32Bits(float value)=>unchecked((uint)SingleToInt32Bits(value));public static float UInt32BitsToSingle(uint value)=>Int32BitsToSingle(unchecked((int)value));
 [DllImport("nilframework",EntryPoint="hex_bitconverter_double_bits",CallingConvention=CallingConvention.Cdecl)]static extern long DoubleBits(double value);
 [DllImport("nilframework",EntryPoint="hex_bitconverter_double_from_bits",CallingConvention=CallingConvention.Cdecl)]static extern double DoubleFromBits(long value);
 [DllImport("nilframework",EntryPoint="hex_bitconverter_single_bits",CallingConvention=CallingConvention.Cdecl)]static extern int SingleBits(float value);
 [DllImport("nilframework",EntryPoint="hex_bitconverter_single_from_bits",CallingConvention=CallingConvention.Cdecl)]static extern float SingleFromBits(int value);
}
