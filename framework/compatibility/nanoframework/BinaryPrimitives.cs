using System;
namespace System.Buffers.Binary;
// nanoFramework SpanByte profile; ordinary managed bounds checks and GC roots.
public static class BinaryPrimitives {
 private static ulong Read(SpanByte data,int size,bool big){if(data.Length<size)throw new ArgumentOutOfRangeException(nameof(data));ulong value=0;for(int i=0;i<size;i++)value|=(ulong)data[i]<<(8*(big?size-i-1:i));return value;}
 private static void Write(SpanByte data,ulong value,int size,bool big){if(data.Length<size)throw new ArgumentOutOfRangeException(nameof(data));for(int i=0;i<size;i++)data[i]=unchecked((byte)(value>>(8*(big?size-i-1:i))));}
 private static ulong Reverse(ulong value,int size){ulong result=0;for(int i=0;i<size;i++){result=(result<<8)|(value&255);value>>=8;}return result;}
 public static short ReadInt16BigEndian(SpanByte source)=>unchecked((short)Read(source,2,true));
 public static void WriteInt16BigEndian(SpanByte destination,short value)=>Write(destination,unchecked((ulong)value),2,true);
 public static bool TryReadInt16BigEndian(SpanByte source,out short value){value=0;if(source.Length<2)return false;value=ReadInt16BigEndian(source);return true;}
 public static bool TryWriteInt16BigEndian(SpanByte destination,short value){if(destination.Length<2)return false;WriteInt16BigEndian(destination,value);return true;}
 public static short ReadInt16LittleEndian(SpanByte source)=>unchecked((short)Read(source,2,false));
 public static void WriteInt16LittleEndian(SpanByte destination,short value)=>Write(destination,unchecked((ulong)value),2,false);
 public static bool TryReadInt16LittleEndian(SpanByte source,out short value){value=0;if(source.Length<2)return false;value=ReadInt16LittleEndian(source);return true;}
 public static bool TryWriteInt16LittleEndian(SpanByte destination,short value){if(destination.Length<2)return false;WriteInt16LittleEndian(destination,value);return true;}
 public static short ReverseEndianness(short value)=>unchecked((short)Reverse(unchecked((ulong)value),2));
 public static ushort ReadUInt16BigEndian(SpanByte source)=>unchecked((ushort)Read(source,2,true));
 public static void WriteUInt16BigEndian(SpanByte destination,ushort value)=>Write(destination,unchecked((ulong)value),2,true);
 public static bool TryReadUInt16BigEndian(SpanByte source,out ushort value){value=0;if(source.Length<2)return false;value=ReadUInt16BigEndian(source);return true;}
 public static bool TryWriteUInt16BigEndian(SpanByte destination,ushort value){if(destination.Length<2)return false;WriteUInt16BigEndian(destination,value);return true;}
 public static ushort ReadUInt16LittleEndian(SpanByte source)=>unchecked((ushort)Read(source,2,false));
 public static void WriteUInt16LittleEndian(SpanByte destination,ushort value)=>Write(destination,unchecked((ulong)value),2,false);
 public static bool TryReadUInt16LittleEndian(SpanByte source,out ushort value){value=0;if(source.Length<2)return false;value=ReadUInt16LittleEndian(source);return true;}
 public static bool TryWriteUInt16LittleEndian(SpanByte destination,ushort value){if(destination.Length<2)return false;WriteUInt16LittleEndian(destination,value);return true;}
 public static ushort ReverseEndianness(ushort value)=>unchecked((ushort)Reverse(unchecked((ulong)value),2));
 public static int ReadInt32BigEndian(SpanByte source)=>unchecked((int)Read(source,4,true));
 public static void WriteInt32BigEndian(SpanByte destination,int value)=>Write(destination,unchecked((ulong)value),4,true);
 public static bool TryReadInt32BigEndian(SpanByte source,out int value){value=0;if(source.Length<4)return false;value=ReadInt32BigEndian(source);return true;}
 public static bool TryWriteInt32BigEndian(SpanByte destination,int value){if(destination.Length<4)return false;WriteInt32BigEndian(destination,value);return true;}
 public static int ReadInt32LittleEndian(SpanByte source)=>unchecked((int)Read(source,4,false));
 public static void WriteInt32LittleEndian(SpanByte destination,int value)=>Write(destination,unchecked((ulong)value),4,false);
 public static bool TryReadInt32LittleEndian(SpanByte source,out int value){value=0;if(source.Length<4)return false;value=ReadInt32LittleEndian(source);return true;}
 public static bool TryWriteInt32LittleEndian(SpanByte destination,int value){if(destination.Length<4)return false;WriteInt32LittleEndian(destination,value);return true;}
 public static int ReverseEndianness(int value)=>unchecked((int)Reverse(unchecked((ulong)value),4));
 public static uint ReadUInt32BigEndian(SpanByte source)=>unchecked((uint)Read(source,4,true));
 public static void WriteUInt32BigEndian(SpanByte destination,uint value)=>Write(destination,unchecked((ulong)value),4,true);
 public static bool TryReadUInt32BigEndian(SpanByte source,out uint value){value=0;if(source.Length<4)return false;value=ReadUInt32BigEndian(source);return true;}
 public static bool TryWriteUInt32BigEndian(SpanByte destination,uint value){if(destination.Length<4)return false;WriteUInt32BigEndian(destination,value);return true;}
 public static uint ReadUInt32LittleEndian(SpanByte source)=>unchecked((uint)Read(source,4,false));
 public static void WriteUInt32LittleEndian(SpanByte destination,uint value)=>Write(destination,unchecked((ulong)value),4,false);
 public static bool TryReadUInt32LittleEndian(SpanByte source,out uint value){value=0;if(source.Length<4)return false;value=ReadUInt32LittleEndian(source);return true;}
 public static bool TryWriteUInt32LittleEndian(SpanByte destination,uint value){if(destination.Length<4)return false;WriteUInt32LittleEndian(destination,value);return true;}
 public static uint ReverseEndianness(uint value)=>unchecked((uint)Reverse(unchecked((ulong)value),4));
 public static long ReadInt64BigEndian(SpanByte source)=>unchecked((long)Read(source,8,true));
 public static void WriteInt64BigEndian(SpanByte destination,long value)=>Write(destination,unchecked((ulong)value),8,true);
 public static bool TryReadInt64BigEndian(SpanByte source,out long value){value=0;if(source.Length<8)return false;value=ReadInt64BigEndian(source);return true;}
 public static bool TryWriteInt64BigEndian(SpanByte destination,long value){if(destination.Length<8)return false;WriteInt64BigEndian(destination,value);return true;}
 public static long ReadInt64LittleEndian(SpanByte source)=>unchecked((long)Read(source,8,false));
 public static void WriteInt64LittleEndian(SpanByte destination,long value)=>Write(destination,unchecked((ulong)value),8,false);
 public static bool TryReadInt64LittleEndian(SpanByte source,out long value){value=0;if(source.Length<8)return false;value=ReadInt64LittleEndian(source);return true;}
 public static bool TryWriteInt64LittleEndian(SpanByte destination,long value){if(destination.Length<8)return false;WriteInt64LittleEndian(destination,value);return true;}
 public static long ReverseEndianness(long value)=>unchecked((long)Reverse(unchecked((ulong)value),8));
 public static ulong ReadUInt64BigEndian(SpanByte source)=>unchecked((ulong)Read(source,8,true));
 public static void WriteUInt64BigEndian(SpanByte destination,ulong value)=>Write(destination,unchecked((ulong)value),8,true);
 public static bool TryReadUInt64BigEndian(SpanByte source,out ulong value){value=0;if(source.Length<8)return false;value=ReadUInt64BigEndian(source);return true;}
 public static bool TryWriteUInt64BigEndian(SpanByte destination,ulong value){if(destination.Length<8)return false;WriteUInt64BigEndian(destination,value);return true;}
 public static ulong ReadUInt64LittleEndian(SpanByte source)=>unchecked((ulong)Read(source,8,false));
 public static void WriteUInt64LittleEndian(SpanByte destination,ulong value)=>Write(destination,unchecked((ulong)value),8,false);
 public static bool TryReadUInt64LittleEndian(SpanByte source,out ulong value){value=0;if(source.Length<8)return false;value=ReadUInt64LittleEndian(source);return true;}
 public static bool TryWriteUInt64LittleEndian(SpanByte destination,ulong value){if(destination.Length<8)return false;WriteUInt64LittleEndian(destination,value);return true;}
 public static ulong ReverseEndianness(ulong value)=>unchecked((ulong)Reverse(unchecked((ulong)value),8));
 public static byte ReverseEndianness(byte value)=>value;
 public static sbyte ReverseEndianness(sbyte value)=>value;
}
