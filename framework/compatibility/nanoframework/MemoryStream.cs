using System;
namespace System.IO;
// Bounded nanoFramework stream profile. No native service or finalizer required.
public class MemoryStream : Stream {
 public const int MaximumLength=65535;
 private byte[] data;
 private int length,position;
 private readonly bool expandable,writable;
 private bool open=true;
 public MemoryStream(){data=new byte[256];expandable=true;writable=true;}
 public MemoryStream(byte[] buffer):this(buffer,true){}
 public MemoryStream(byte[] buffer,bool isWritable){if(buffer==null)throw new ArgumentNullException(nameof(buffer));if(buffer.Length>MaximumLength)throw new ArgumentOutOfRangeException(nameof(buffer));data=buffer;length=buffer.Length;writable=isWritable;}
 private void Ready(){if(!open)throw new ObjectDisposedException(nameof(MemoryStream));}
 private void Writable(){Ready();if(!writable)throw new NotSupportedException("Stream is read-only.");}
 private static int Size(long n){if(n<0 || n>MaximumLength)throw new ArgumentOutOfRangeException("value");return (int)n;}
 private static void Range(byte[] buffer,int offset,int count){if(buffer==null)throw new ArgumentNullException(nameof(buffer));if(offset<0)throw new ArgumentOutOfRangeException(nameof(offset));if(count<0)throw new ArgumentOutOfRangeException(nameof(count));if(offset>buffer.Length || count>buffer.Length-offset)throw new ArgumentException("Invalid buffer range.");}
 private void Grow(int needed){
  if(needed<=data.Length)return;if(!expandable)throw new NotSupportedException("Stream buffer is not expandable.");
  int capacity=data.Length>MaximumLength/2?MaximumLength:data.Length*2;if(capacity<needed)capacity=needed;
  var next=new byte[capacity];Array.Copy(data,0,next,0,length);data=next;
 }
 public override bool CanRead=>open;
 public override bool CanWrite=>open && writable;
 public override bool CanSeek=>open;
 public override long Length {get{Ready();return length;}}
 public override long Position {get{Ready();return position;}set{Ready();position=Size(value);}}
 public override int Read(byte[] buffer,int offset,int count){Ready();Range(buffer,offset,count);int n=length-position;if(n<=0)return 0;if(n>count)n=count;Array.Copy(data,position,buffer,offset,n);position+=n;return n;}
 public override int ReadByte(){Ready();return position>=length?-1:data[position++];}
 public override void Write(byte[] buffer,int offset,int count){
  Writable();Range(buffer,offset,count);if(count>MaximumLength-position)throw new ArgumentOutOfRangeException(nameof(count));int end=position+count;
  Grow(end);if(position>length)Array.Clear(data,length,position-length);
  Array.Copy(buffer,offset,data,position,count);position=end;if(end>length)length=end;
 }
 public override void WriteByte(byte value){Writable();if(position==MaximumLength)throw new ArgumentOutOfRangeException(nameof(value));Grow(position+1);if(position>length)Array.Clear(data,length,position-length);data[position++]=value;if(position>length)length=position;}
 public override long Seek(long offset,SeekOrigin origin){
  Ready();if(origin<SeekOrigin.Begin || origin>SeekOrigin.End)throw new ArgumentException("Invalid origin.",nameof(origin));
  long start=origin==SeekOrigin.Begin?0:origin==SeekOrigin.Current?position:length;
  if(offset< -start)throw new IOException("Seek before start.");if(offset>MaximumLength-start)throw new ArgumentOutOfRangeException(nameof(offset));position=(int)(start+offset);return position;
 }
 public override void SetLength(long value){Writable();int size=Size(value);Grow(size);if(size>length)Array.Clear(data,length,size-length);length=size;if(position>size)position=size;}
 public override void Flush(){}
 public virtual byte[] GetBuffer()=>data;
 public virtual byte[] ToArray(){var result=new byte[length];Array.Copy(data,0,result,0,length);return result;}
 public virtual void WriteTo(Stream stream){if(stream==null)throw new ArgumentNullException(nameof(stream));Ready();stream.Write(data,0,length);}
 protected override void Dispose(bool disposing){if(disposing)open=false;}
}
