using System;
using System.IO;
namespace MemoryStreamTests;
public static class Cases {
 static int Hash(byte[] bytes){int h=17;for(int i=0;i<bytes.Length;i++)h=unchecked(h*31+bytes[i]);return h;}
 public static int Dynamic(){using(var s=new MemoryStream()){
  for(int i=0;i<600;i++)s.WriteByte((byte)i);s.Position=0;byte[] b=new byte[20];if(s.Read(b,1,10)!=10 || b[0]!=0 || b[11]!=0)return 1;
  s.Seek(10,SeekOrigin.End);s.WriteByte(99);if(s.Length!=611)return 2;
  s.SetLength(700);s.Position=600;for(int i=600;i<610;i++)if(s.ReadByte()!=0)return 3;
  s.SetLength(20);s.SetLength(40);s.Position=20;for(int i=20;i<40;i++)if(s.ReadByte()!=0)return 4;
  using(var dest=new MemoryStream()){s.WriteTo(dest);s.Position=0;s.CopyTo(dest,7);if(dest.Length!=80)return 5;return Hash(dest.ToArray());}
 }}
 public static int Borrowed(){byte[] b={0,1,2,3,4,5,6,7};using(var s=new MemoryStream(b)){
  s.Position=2;s.Write(b,0,6);if(b[2]!=0 || b[7]!=5)return 1;s.Position=0;s.Read(b,1,7);if(b[1]!=0 || b[7]!=4)return 2;
  s.SetLength(2);s.SetLength(8);for(int i=2;i<8;i++)if(b[i]!=0)return 3;
  s.Position=8;if(s.ReadByte()!=-1)return 4;return Hash(s.ToArray());
 }}
 public static int Closed(){var s=new MemoryStream();s.WriteByte(42);s.Dispose();s.Dispose();if(s.CanRead || s.CanWrite || s.CanSeek || s.ToArray()[0]!=42)return 1;
  try{long length=s.Length;return 2;}catch(ObjectDisposedException){}
  try{s.ReadByte();return 3;}catch(ObjectDisposedException){}
  try{s.WriteByte(1);return 4;}catch(ObjectDisposedException){}return 255;
 }
 public static int Errors(){
  using(var s=new MemoryStream(new byte[4],false)){
   try{s.WriteByte(1);return 1;}catch(NotSupportedException){}
   try{s.SetLength(0);return 2;}catch(NotSupportedException){}
   try{s.Read(new byte[4],3,2);return 3;}catch(ArgumentException){}
   try{s.Seek(-1,SeekOrigin.Begin);return 4;}catch(IOException){}
  }
  using(var s=new MemoryStream(new byte[4]))try{s.SetLength(5);return 5;}catch(NotSupportedException){}
  try{new MemoryStream(null);return 6;}catch(ArgumentNullException){}
  return 255;
 }
#if MEMORY_PROFILE
 public static int Compact(){using(var s=new MemoryStream()){
  if(s.GetBuffer().Length!=256)return 1;
  try{s.Position=65536;return 2;}catch(ArgumentOutOfRangeException){}
  try{s.Seek(long.MaxValue,SeekOrigin.Current);return 3;}catch(ArgumentOutOfRangeException){}
  s.Position=65535;try{s.WriteByte(1);return 4;}catch(ArgumentOutOfRangeException){}
  s.Position=600;try{s.SetLength(50000);return 5;}catch(OutOfMemoryException){}
  if(s.Length!=0 || s.Position!=600)return 6;s.Position=0;s.WriteByte(9);if(s.ToArray()[0]!=9)return 7;
 }var b=new byte[]{1,2};var borrowed=new MemoryStream(b,false);if(borrowed.GetBuffer()!=b)return 8;borrowed.Dispose();if(borrowed.GetBuffer()!=b)return 9;return 255;}
#endif
}
