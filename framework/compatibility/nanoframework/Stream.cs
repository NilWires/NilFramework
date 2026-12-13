using System;
namespace System.IO;
public class IOException : SystemException { public IOException():base("I/O error."){} public IOException(string message):base(message){} public IOException(string message,Exception innerException):base(message,innerException){} }
public enum SeekOrigin { Begin=0,Current=1,End=2 }
public abstract class Stream : IDisposable {
    public abstract bool CanRead {get;} public abstract bool CanWrite {get;} public abstract bool CanSeek {get;}
    public virtual bool CanTimeout=>false;
    public abstract long Length {get;} public abstract long Position {get;set;}
    public virtual int ReadTimeout {get=>throw new InvalidOperationException();set=>throw new InvalidOperationException();}
    public virtual int WriteTimeout {get=>throw new InvalidOperationException();set=>throw new InvalidOperationException();}
    public abstract int Read(byte[] buffer,int offset,int count);
    public abstract void Write(byte[] buffer,int offset,int count);
    public virtual int Read(SpanByte buffer)=>Read(buffer.Data,buffer.Offset,buffer.Length);
    public virtual void Write(SpanByte buffer)=>Write(buffer.Data,buffer.Offset,buffer.Length);
    public virtual int ReadByte(){var b=new byte[1];return Read(b,0,1)==0?-1:b[0];}
    public virtual void WriteByte(byte value){Write(new byte[]{value},0,1);}
    public abstract void Flush();public abstract long Seek(long offset,SeekOrigin origin);public abstract void SetLength(long value);
    public void CopyTo(Stream destination)=>CopyTo(destination,256);
    public void CopyTo(Stream destination,int bufferSize){if(destination==null)throw new ArgumentNullException("destination");if(bufferSize<=0)throw new ArgumentOutOfRangeException("bufferSize");if(!CanRead||!destination.CanWrite)throw new NotSupportedException();var b=new byte[bufferSize];int n;while((n=Read(b,0,b.Length))!=0)destination.Write(b,0,n);}
    protected virtual void Dispose(bool disposing){}
    public void Dispose(){Dispose(true);}
    public virtual void Close()=>Dispose();
}
