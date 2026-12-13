using System;
using System.Text;
using System.Runtime.InteropServices;
namespace System.IO;

public enum FileMode { CreateNew=1,Create=2,Open=3,OpenOrCreate=4,Truncate=5,Append=6 }
[Flags] public enum FileAccess { Read=1,Write=2,ReadWrite=3 }
[Flags] public enum FileShare { None=0,Read=1,Write=2,ReadWrite=3 }
[Flags] public enum FileAttributes { ReadOnly=1,Hidden=2,System=4,Directory=16,Archive=32,Normal=128 }
public class FileNotFoundException : IOException {public FileNotFoundException():base("File not found."){}public FileNotFoundException(string message):base(message){} }
internal static class FileNative {
 internal static int Check(int n){if(n==-6)throw new NotSupportedException("No filesystem provider is installed.");if(n==-13)throw new FileNotFoundException();if(n<0)throw new IOException("Filesystem operation failed.");return n;}
 internal static byte[] PathBytes(string path){
  if(path==null)throw new ArgumentNullException(nameof(path));if(path.Length==0)throw new ArgumentException("Empty path.",nameof(path));
  for(int i=0;i<path.Length;i++)if(path[i]=='\0')throw new ArgumentException("NUL in path.",nameof(path));
  var b=new UTF8Encoding(false,true).GetBytes(path);if(b.Length>255)throw new ArgumentException("Path exceeds compact filesystem limit.",nameof(path));return b;
 }
 [DllImport("nilframework",EntryPoint="hex_file_open",CallingConvention=CallingConvention.Cdecl)]internal static extern int Open(byte[] p,int n,int mode,int access,int share);
 [DllImport("nilframework",EntryPoint="hex_file_close",CallingConvention=CallingConvention.Cdecl)]internal static extern int Close(int token);
 [DllImport("nilframework",EntryPoint="hex_file_read",CallingConvention=CallingConvention.Cdecl)]internal static extern int Read(int token,byte[] b,int offset,int count);
 [DllImport("nilframework",EntryPoint="hex_file_write",CallingConvention=CallingConvention.Cdecl)]internal static extern int Write(int token,byte[] b,int offset,int count);
 [DllImport("nilframework",EntryPoint="hex_file_seek",CallingConvention=CallingConvention.Cdecl)]internal static extern int Seek(int token,int offset,int origin);
 [DllImport("nilframework",EntryPoint="hex_file_length",CallingConvention=CallingConvention.Cdecl)]internal static extern int Length(int token);
 [DllImport("nilframework",EntryPoint="hex_file_resize",CallingConvention=CallingConvention.Cdecl)]internal static extern int Resize(int token,int length);
 [DllImport("nilframework",EntryPoint="hex_file_flush",CallingConvention=CallingConvention.Cdecl)]internal static extern int Flush(int token);
 [DllImport("nilframework",EntryPoint="hex_file_attributes",CallingConvention=CallingConvention.Cdecl)]internal static extern int Attributes(byte[] p,int n,int set,int value);
 [DllImport("nilframework",EntryPoint="hex_file_delete",CallingConvention=CallingConvention.Cdecl)]internal static extern int Delete(byte[] p,int n);
}
public class FileStream : Stream {
 private int handle;
 private readonly FileAccess access;
 private readonly bool append;
 private readonly int appendStart;
 public string Name {get;}
 public FileStream(string path,FileMode mode):this(path,mode,mode==FileMode.Append?FileAccess.Write:FileAccess.ReadWrite,FileShare.None){}
 public FileStream(string path,FileMode mode,FileAccess access):this(path,mode,access,FileShare.None){}
 public FileStream(string path,FileMode mode,FileAccess access,FileShare share):this(path,mode,access,share,256){}
 public FileStream(string path,FileMode mode,FileAccess access,FileShare share,int bufferSize){
  byte[] bytes=FileNative.PathBytes(path);
  if(mode<FileMode.CreateNew || mode>FileMode.Append)throw new ArgumentOutOfRangeException(nameof(mode));
  if(access<FileAccess.Read || access>FileAccess.ReadWrite)throw new ArgumentOutOfRangeException(nameof(access));
  if(((int)share&~3)!=0)throw new ArgumentOutOfRangeException(nameof(share));
  if(bufferSize<=0)throw new ArgumentOutOfRangeException(nameof(bufferSize));
  if((mode==FileMode.Append && access!=FileAccess.Write) || (access==FileAccess.Read && mode!=FileMode.Open && mode!=FileMode.OpenOrCreate))throw new ArgumentException("Invalid file mode/access combination.");
  Name=path;this.access=access;append=mode==FileMode.Append;
  int token=FileNative.Check(FileNative.Open(bytes,bytes.Length,(int)mode,(int)access,(int)share));
  if(token==0)throw new IOException("Invalid file handle.");handle=token;
  try{if(append)appendStart=FileNative.Check(FileNative.Seek(handle,0,2));}catch{int h=handle;handle=0;FileNative.Close(h);throw;}
 }
 private void Ready(){if(handle==0)throw new ObjectDisposedException(nameof(FileStream));}
 private static int Size(long n){if(n<0)throw new ArgumentOutOfRangeException("value");if(n>int.MaxValue)throw new NotSupportedException("Compact filesystem positions are limited to Int32.MaxValue.");return (int)n;}
 private static void Range(byte[] b,int offset,int count){if(b==null)throw new ArgumentNullException("buffer");if(offset<0)throw new ArgumentOutOfRangeException(nameof(offset));if(count<0)throw new ArgumentOutOfRangeException(nameof(count));if(offset>b.Length || count>b.Length-offset)throw new ArgumentException("Invalid buffer range.");}
 public override bool CanRead=>handle!=0 && (access&FileAccess.Read)!=0;
 public override bool CanWrite=>handle!=0 && (access&FileAccess.Write)!=0;
 public override bool CanSeek=>handle!=0;
 public override long Length {get{Ready();return FileNative.Check(FileNative.Length(handle));}}
 public override long Position {get{Ready();return FileNative.Check(FileNative.Seek(handle,0,1));}set{Seek(Size(value),SeekOrigin.Begin);}}
 public override int Read(byte[] buffer,int offset,int count){Range(buffer,offset,count);Ready();if(!CanRead)throw new NotSupportedException();return FileNative.Check(FileNative.Read(handle,buffer,offset,count));}
 public override void Write(byte[] buffer,int offset,int count){Range(buffer,offset,count);Ready();if(!CanWrite)throw new NotSupportedException();while(count>0){int n=FileNative.Check(FileNative.Write(handle,buffer,offset,count));if(n==0)throw new IOException("Filesystem write made no progress.");offset+=n;count-=n;}}
 public override long Seek(long offset,SeekOrigin origin){
  Ready();if(origin<SeekOrigin.Begin || origin>SeekOrigin.End)throw new ArgumentOutOfRangeException(nameof(origin));
  long start=origin==SeekOrigin.Begin?0:origin==SeekOrigin.Current?Position:Length;
  if(offset< -start || offset>int.MaxValue-start)throw new IOException("Seek outside compact file bounds.");
  int target=(int)(start+offset);if(append && target<appendStart)throw new IOException("Seek before append start.");
  return FileNative.Check(FileNative.Seek(handle,target,0));
 }
 public override void SetLength(long value){Ready();if(!CanWrite)throw new NotSupportedException();int size=Size(value);if(append && size<appendStart)throw new IOException("Truncate before append start.");FileNative.Check(FileNative.Resize(handle,size));if(Position>size)Position=size;}
 public override void Flush(){Ready();FileNative.Check(FileNative.Flush(handle));}
 protected override void Dispose(bool disposing){if(handle==0)return;int h=handle;handle=0;FileNative.Check(FileNative.Close(h));}
}
public static partial class File {
 public static FileStream Create(string path)=>new FileStream(path,FileMode.Create);
 public static FileStream Create(string path,int bufferSize)=>new FileStream(path,FileMode.Create,FileAccess.ReadWrite,FileShare.None,bufferSize);
 public static FileStream Open(string path,FileMode mode)=>new FileStream(path,mode);
 public static FileStream Open(string path,FileMode mode,FileAccess access)=>new FileStream(path,mode,access);
 public static FileStream Open(string path,FileMode mode,FileAccess access,FileShare share)=>new FileStream(path,mode,access,share);
 public static FileStream OpenRead(string path)=>new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
 public static FileStream OpenWrite(string path)=>new FileStream(path,FileMode.OpenOrCreate,FileAccess.Write);
 public static bool Exists(string path){if(path==null || path.Length==0)return false;try{var b=FileNative.PathBytes(path);int a=FileNative.Attributes(b,b.Length,0,0);return a>=0 && (a&16)==0;}catch(ArgumentException){return false;}}
 public static FileAttributes GetAttributes(string path){var b=FileNative.PathBytes(path);return (FileAttributes)FileNative.Check(FileNative.Attributes(b,b.Length,0,0));}
 public static void SetAttributes(string path,FileAttributes value){var b=FileNative.PathBytes(path);FileNative.Check(FileNative.Attributes(b,b.Length,1,(int)value));}
 public static void Delete(string path){var b=FileNative.PathBytes(path);int e=FileNative.Delete(b,b.Length);if(e!=-13)FileNative.Check(e);}
 public static byte[] ReadAllBytes(string path){using(var s=OpenRead(path)){var b=new byte[(int)s.Length];int offset=0;while(offset<b.Length){int n=s.Read(b,offset,b.Length-offset);if(n==0)throw new IOException("File shortened while reading.");offset+=n;}return b;}}
 public static void WriteAllBytes(string path,byte[] bytes){if(bytes==null)throw new ArgumentNullException(nameof(bytes));using(var s=Create(path))s.Write(bytes,0,bytes.Length);}
 public static string ReadAllText(string path){var b=ReadAllBytes(path);int offset=b.Length>=3 && b[0]==239 && b[1]==187 && b[2]==191?3:0;return Encoding.UTF8.GetString(b,offset,b.Length-offset);}
 public static void WriteAllText(string path,string contents){if(contents==null)throw new ArgumentNullException(nameof(contents));WriteAllBytes(path,Encoding.UTF8.GetBytes(contents));}
 public static void AppendAllText(string path,string contents){if(contents==null)throw new ArgumentNullException(nameof(contents));var b=Encoding.UTF8.GetBytes(contents);using(var s=new FileStream(path,FileMode.Append))s.Write(b,0,b.Length);}
 public static void Copy(string sourceFileName,string destFileName)=>Copy(sourceFileName,destFileName,false);
 public static void Copy(string sourceFileName,string destFileName,bool overwrite){using(var source=OpenRead(sourceFileName))using(var dest=new FileStream(destFileName,overwrite?FileMode.Create:FileMode.CreateNew,FileAccess.Write))source.CopyTo(dest);}
}
public static partial class Directory {
 public static bool Exists(string path){if(path==null || path.Length==0)return false;try{var b=FileNative.PathBytes(path);int a=FileNative.Attributes(b,b.Length,0,0);return a>=0 && (a&16)!=0;}catch(ArgumentException){return false;}}
}
