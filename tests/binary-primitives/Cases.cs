using System;using System.Buffers.Binary;
namespace BinaryPrimitiveTests;
public static class Cases {
 static uint Fold(uint h,ulong n){h=unchecked((h^(uint)n)*16777619);return unchecked((h^(uint)(n>>32))*16777619);}
 public static int ReadWrite(){uint h=2166136261;
  ulong[] values={0,1,255,256,65535,65536,2147483647,2147483648,4294967295,4294967296,9223372036854775807,9223372036854775808,ulong.MaxValue};
  foreach(ulong value in values){byte[] b=new byte[8];
   BinaryPrimitives.WriteUInt64BigEndian(b,value);h=Fold(h,BinaryPrimitives.ReadUInt64BigEndian(b));h=Fold(h,BinaryPrimitives.ReadUInt64LittleEndian(b));h=Fold(h,unchecked((ulong)BinaryPrimitives.ReadInt64BigEndian(b)));
   BinaryPrimitives.WriteInt64LittleEndian(b,unchecked((long)value));h=Fold(h,unchecked((ulong)BinaryPrimitives.ReadInt64LittleEndian(b)));
   BinaryPrimitives.WriteUInt32BigEndian(b,unchecked((uint)value));h=Fold(h,BinaryPrimitives.ReadUInt32BigEndian(b));h=Fold(h,unchecked((ulong)BinaryPrimitives.ReadInt32LittleEndian(b)));
   BinaryPrimitives.WriteInt32LittleEndian(b,unchecked((int)value));h=Fold(h,unchecked((ulong)BinaryPrimitives.ReadInt32LittleEndian(b)));
   BinaryPrimitives.WriteUInt16BigEndian(b,unchecked((ushort)value));h=Fold(h,BinaryPrimitives.ReadUInt16BigEndian(b));h=Fold(h,unchecked((ulong)BinaryPrimitives.ReadInt16LittleEndian(b)));
   BinaryPrimitives.WriteInt16LittleEndian(b,unchecked((short)value));h=Fold(h,unchecked((ulong)BinaryPrimitives.ReadInt16LittleEndian(b)));
   h=Fold(h,BinaryPrimitives.ReverseEndianness(value));h=Fold(h,BinaryPrimitives.ReverseEndianness(unchecked((uint)value)));h=Fold(h,BinaryPrimitives.ReverseEndianness(unchecked((ushort)value)));GC.Collect();
  }return unchecked((int)h);
 }
 public static int Errors(){int flags=0;byte[] data={1,2,3};try{BinaryPrimitives.ReadUInt32BigEndian(data);}catch(ArgumentOutOfRangeException){flags|=1;}try{BinaryPrimitives.WriteInt64LittleEndian(data,1);}catch(ArgumentOutOfRangeException){flags|=2;}if(!BinaryPrimitives.TryReadUInt32BigEndian(data,out uint value)&&value==0)flags|=4;if(!BinaryPrimitives.TryWriteInt64BigEndian(data,1)&&data[0]==1&&data[1]==2&&data[2]==3)flags|=8;byte[] wide=new byte[8];if(BinaryPrimitives.TryWriteInt64BigEndian(wide,long.MinValue)&&BinaryPrimitives.TryReadInt64BigEndian(wide,out long v)&&v==long.MinValue)flags|=16;return flags==31?255:1;}
 public static int Slices(){byte[] data={11,12,13,14,15,16,17,18};
#if NILFRAMEWORK_BINARY_TEST
  SpanByte target=new SpanByte(data,2,4);
#else
  Span<byte> target=data.AsSpan(2,4);
#endif
  BinaryPrimitives.WriteInt32BigEndian(target,-1234567);GC.Collect();return BinaryPrimitives.ReadInt32BigEndian(target)== -1234567&&data[0]==11&&data[1]==12&&data[6]==17&&data[7]==18?255:1;
 }
}
