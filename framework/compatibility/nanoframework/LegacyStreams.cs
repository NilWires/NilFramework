using System;using System.IO;using System.Text;
namespace Windows.Storage.Streams;
public enum ByteOrder {LittleEndian=0}
public enum UnicodeEncoding {Utf8=0}
public enum InputStreamOptions {None=0,Partial=1,ReadAhead=2}
public interface IBuffer {uint Capacity {get;}uint Length {get;set;}}
public interface IInputStream {uint Read(IBuffer buffer,uint count,InputStreamOptions options);}
public interface IOutputStream {uint UnstoredBufferLength {get;set;}bool Flush();void Write(byte[] buffer);uint Store();}
public interface IRandomAccessStream : IDisposable,IInputStream,IOutputStream {bool CanRead {get;}bool CanWrite {get;}ulong Position {get;}ulong Size {get;set;}void Seek(ulong position);}
internal sealed class ByteBuffer : IBuffer {
 internal readonly byte[] data;private uint length;
 internal ByteBuffer(uint capacity){if(capacity>65535)throw new ArgumentOutOfRangeException(nameof(capacity));data=new byte[(int)capacity];}
 public uint Capacity=>(uint)data.Length;public uint Length {get=>length;set{if(value>Capacity)throw new ArgumentOutOfRangeException(nameof(value));length=value;}}
 internal static ByteBuffer Require(IBuffer buffer){if(buffer==null)throw new ArgumentNullException(nameof(buffer));var value=buffer as ByteBuffer;if(value==null)throw new NotSupportedException("Buffer storage must be owned by this stream profile.");return value;}
 internal static void Options(InputStreamOptions options){if((uint)options>2)throw new ArgumentOutOfRangeException(nameof(options));}
}
public sealed class InMemoryRandomAccessStream : IRandomAccessStream {
 private MemoryStream stream=new MemoryStream();private uint pending;
 private void Alive(){if(stream==null)throw new ObjectDisposedException(nameof(InMemoryRandomAccessStream));}
 public bool CanRead=>stream!=null;public bool CanWrite=>stream!=null;
 public ulong Position {get{Alive();return (ulong)stream.Position;}}public ulong Length {get{Alive();return (ulong)stream.Length;}}
 public ulong Size {get=>Length;set{Alive();if(value>65535)throw new ArgumentOutOfRangeException(nameof(value));stream.SetLength((long)value);}}
 public uint UnstoredBufferLength {get{Alive();return pending;}set{Alive();if(value!=pending)throw new NotSupportedException("Pending length is controlled by writes and Store.");}}
 public void Seek(ulong position){Alive();if(position>65535)throw new ArgumentOutOfRangeException(nameof(position));stream.Position=(long)position;}
 public uint Read(IBuffer buffer,uint count,InputStreamOptions options){Alive();ByteBuffer.Options(options);var b=ByteBuffer.Require(buffer);if(count>b.Capacity)throw new ArgumentOutOfRangeException(nameof(count));int n=stream.Read(b.data,0,(int)count);b.Length=(uint)n;return (uint)n;}
 public void Write(byte[] buffer){Alive();if(buffer==null)throw new ArgumentNullException(nameof(buffer));if(buffer.Length>65535-stream.Position || (uint)buffer.Length>65535-pending)throw new InvalidOperationException("Compact stream limit exceeded.");stream.Write(buffer,0,buffer.Length);pending+=(uint)buffer.Length;}
 public uint Store(){Alive();uint n=pending;pending=0;return n;}public bool Flush(){Store();return true;}
 public void Dispose(){if(stream==null)return;stream.Dispose();stream=null;pending=0;}
}
public sealed class DataWriter : IDisposable {
 private IOutputStream stream;private bool disposed;
 public DataWriter(){throw new NotSupportedException("An explicit output stream is required.");}
 public DataWriter(IOutputStream outputStream){stream=outputStream??throw new ArgumentNullException(nameof(outputStream));}
 private IOutputStream Stream(){if(disposed)throw new ObjectDisposedException(nameof(DataWriter));if(stream==null)throw new InvalidOperationException("Output stream is detached.");return stream;}
 public ByteOrder ByteOrder=>ByteOrder.LittleEndian;public UnicodeEncoding UnicodeEncoding=>UnicodeEncoding.Utf8;
 public uint UnstoredBufferLength=>Stream().UnstoredBufferLength;public bool Flush()=>Stream().Flush();public uint Store()=>Stream().Store();
 public IOutputStream DetachStream(){var value=Stream();stream=null;return value;}
 public uint MeasureString(string value){Stream();return (uint)Encoding.UTF8.GetByteCount(value);}
 public void WriteBytes(byte[] value){if(value==null)throw new ArgumentNullException(nameof(value));Stream().Write(value);}
 public void WriteByte(byte value)=>WriteBytes(new byte[]{value});public void WriteBoolean(bool value)=>WriteByte(value?(byte)1:(byte)0);
 private void Number(ulong value,int count){var bytes=new byte[count];for(int i=0;i<count;i++)bytes[i]=(byte)(value>>(i*8));WriteBytes(bytes);}
 public void WriteInt16(short value)=>Number(unchecked((ulong)value),2);public void WriteUInt16(ushort value)=>Number(value,2);
 public void WriteInt32(int value)=>Number(unchecked((ulong)value),4);public void WriteUInt32(uint value)=>Number(value,4);
 public void WriteInt64(long value)=>Number(unchecked((ulong)value),8);public void WriteUInt64(ulong value)=>Number(value,8);
 public void WriteSingle(float value)=>WriteInt32(BitConverter.SingleToInt32Bits(value));public void WriteDouble(double value)=>WriteInt64(BitConverter.DoubleToInt64Bits(value));
 public void WriteDateTime(DateTime value)=>WriteInt64(value.Ticks);public void WriteTimeSpan(TimeSpan value)=>WriteInt64(value.Ticks);
 public uint WriteString(string value){var b=Encoding.UTF8.GetBytes(value);WriteBytes(b);return (uint)b.Length;}
 public void WriteBuffer(IBuffer buffer)=>WriteBuffer(buffer,0,buffer==null?0:buffer.Length);
 public void WriteBuffer(IBuffer buffer,uint start,uint count){var b=ByteBuffer.Require(buffer);if(start>b.Length || count>b.Length-start)throw new ArgumentOutOfRangeException(nameof(count));var bytes=new byte[(int)count];Array.Copy(b.data,(int)start,bytes,0,(int)count);WriteBytes(bytes);}
 // As in the inspected nanoFramework implementation, disposing the wrapper
 // does not dispose the underlying device stream.
 public void Dispose(){disposed=true;stream=null;}
}
public sealed class DataReader : IDisposable {
 private IInputStream stream;private ByteBuffer buffer;private int position;private bool disposed;private InputStreamOptions options;
 public DataReader(IInputStream inputStream){stream=inputStream??throw new ArgumentNullException(nameof(inputStream));buffer=new ByteBuffer(512);}
 private DataReader(ByteBuffer value){buffer=value;}
 public static DataReader FromBuffer(IBuffer buffer)=>new DataReader(ByteBuffer.Require(buffer));
 private void Alive(){if(disposed)throw new ObjectDisposedException(nameof(DataReader));}
 public ByteOrder ByteOrder=>ByteOrder.LittleEndian;public UnicodeEncoding UnicodeEncoding=>UnicodeEncoding.Utf8;
 public InputStreamOptions InputStreamOptions {get{Alive();return options;}set{Alive();ByteBuffer.Options(value);options=value;}}
 public uint UnconsumedBufferLength {get{Alive();return buffer.Length-(uint)position;}}
 public IInputStream DetachStream(){Alive();var value=stream;stream=null;return value;}
 public uint Load(uint count){Alive();if(stream==null)throw new InvalidOperationException("Input stream is detached.");if(count>buffer.Capacity-UnconsumedBufferLength)throw new InvalidOperationException("Reader buffer limit exceeded.");if(count==0)return 0;
  var incoming=new ByteBuffer(count);uint n=stream.Read(incoming,count,options);if(n>count || n>incoming.Capacity)throw new InvalidOperationException("Invalid input stream byte count.");
  int remaining=(int)UnconsumedBufferLength;Array.Copy(buffer.data,position,buffer.data,0,remaining);Array.Copy(incoming.data,0,buffer.data,remaining,(int)n);buffer.Length=(uint)remaining+n;position=0;return n;
 }
 private int Offset(uint count){Alive();if(count>UnconsumedBufferLength)throw new InvalidOperationException("Not enough buffered input.");return position;}
 private ulong Number(int count){int offset=Offset((uint)count);ulong value=0;for(int i=0;i<count;i++)value|=(ulong)buffer.data[offset+i]<<(i*8);position+=count;return value;}
 public byte ReadByte()=>(byte)Number(1);public bool ReadBoolean()=>ReadByte()!=0;
 public short ReadInt16()=>unchecked((short)Number(2));public ushort ReadUInt16()=>(ushort)Number(2);public int ReadInt32()=>unchecked((int)Number(4));public uint ReadUInt32()=>(uint)Number(4);public long ReadInt64()=>unchecked((long)Number(8));public ulong ReadUInt64()=>Number(8);
 public float ReadSingle()=>BitConverter.Int32BitsToSingle(ReadInt32());public double ReadDouble()=>BitConverter.Int64BitsToDouble(ReadInt64());public DateTime ReadDateTime()=>new DateTime(ReadInt64());public TimeSpan ReadTimeSpan()=>new TimeSpan(ReadInt64());
 public void ReadBytes(byte[] value){if(value==null)throw new ArgumentNullException(nameof(value));int offset=Offset((uint)value.Length);Array.Copy(buffer.data,offset,value,0,value.Length);position+=value.Length;}
 public IBuffer ReadBuffer(uint length){int offset=Offset(length);var value=new ByteBuffer(length);Array.Copy(buffer.data,offset,value.data,0,(int)length);value.Length=length;position+=(int)length;return value;}
 public string ReadString(uint codeUnitCount){int offset=Offset(codeUnitCount);string result=Encoding.UTF8.GetString(buffer.data,offset,(int)codeUnitCount);position+=(int)codeUnitCount;return result;}
 public void Dispose(){disposed=true;stream=null;buffer=null;position=0;}
}
