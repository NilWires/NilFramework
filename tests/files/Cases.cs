using System;
using System.IO;
using System.Runtime.InteropServices;
namespace FileTests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="file_model_fault",CallingConvention=CallingConvention.Cdecl)]static extern void Fault(int kind);
 public static int Basic(){
  if(!Directory.Exists("D:\\") || !Directory.Exists("E:\\") || File.Exists("D:\\"))return 1;
  File.WriteAllText("D:\\alpha","hello\u0416");if(File.ReadAllText("D:\\alpha")!="hello\u0416")return 2;
  File.Copy("D:\\alpha","E:\\beta");if(File.ReadAllText("E:\\beta")!="hello\u0416")return 3;
  try{File.Copy("D:\\alpha","E:\\beta");return 4;}catch(IOException){}
  File.Copy("D:\\alpha","E:\\beta",true);File.AppendAllText("E:\\beta","!");if(File.ReadAllText("E:\\beta")!="hello\u0416!")return 5;
  try{File.Copy("D:\\alpha","D:\\alpha",true);return 13;}catch(IOException){}
  if(File.ReadAllText("D:\\alpha")!="hello\u0416")return 14;
  using(var s=File.Open("D:\\alpha",FileMode.Open)){
   if(!s.CanRead || !s.CanWrite || !s.CanSeek || s.Length!=7)return 6;
   s.Seek(-2,SeekOrigin.End);byte[] guard={99,99,99,99};if(s.Read(guard,1,2)!=2 || guard[0]!=99 || guard[3]!=99 || guard[1]!=208 || guard[2]!=150)return 7;
   s.SetLength(12);s.Position=7;if(s.ReadByte()!=0)return 8;s.SetLength(3);if(s.Position!=3 || s.Length!=3)return 9;
   s.Position=0;s.WriteByte(65);s.Flush();
  }
  File.SetAttributes("E:\\beta",FileAttributes.ReadOnly);if(File.GetAttributes("E:\\beta")!=FileAttributes.ReadOnly)return 10;
  try{File.OpenWrite("E:\\beta").Dispose();return 11;}catch(IOException){}
  File.SetAttributes("E:\\beta",FileAttributes.Normal);File.Delete("E:\\beta");File.Delete("E:\\missing");File.Delete("D:\\alpha");
  return File.Exists("E:\\beta")?12:255;
 }
 public static int Errors(){
  File.WriteAllBytes("D:\\errors",new byte[]{1,2,3});
  using(var s=File.OpenRead("D:\\errors")){
   try{s.Read(new byte[2],1,2);return 1;}catch(ArgumentException){}
   try{s.WriteByte(9);return 2;}catch(NotSupportedException){}
   try{s.Seek(-1,SeekOrigin.Begin);return 3;}catch(IOException){}
   try{s.Position=(long)int.MaxValue+1;return 4;}catch(NotSupportedException){}
   Fault(1);try{s.ReadByte();return 5;}catch(IOException){}
  }
  using(var s=new FileStream("D:\\errors",FileMode.Append))try{s.Position=0;return 6;}catch(IOException){}
  try{File.OpenRead("D:\\missing");return 7;}catch(FileNotFoundException){}
  try{File.OpenRead("D:\\bad\0name");return 8;}catch(ArgumentException){}
  try{File.OpenRead("D:\\..\\escape");return 9;}catch(IOException){}
  var stream=File.OpenWrite("D:\\errors");Fault(2);try{stream.Dispose();return 10;}catch(IOException){}
  stream.Dispose();if(stream.CanRead || stream.CanWrite || stream.CanSeek)return 11;
  try{stream.ReadByte();return 12;}catch(ObjectDisposedException){}
  File.Delete("D:\\errors");return 255;
 }
 public static int Partial(){
  Fault(3);File.WriteAllBytes("D:\\partial",new byte[]{0,1,2,3,4,5,6,7,8});Fault(0);
  var b=File.ReadAllBytes("D:\\partial");for(int i=0;i<9;i++)if(b[i]!=i)return 1;
  using(var s=File.OpenWrite("D:\\partial")){Fault(4);try{s.WriteByte(8);return 2;}catch(IOException){}}
  File.Delete("D:\\partial");return 255;
 }
 public static int Unavailable(){if(File.Exists("D:\\missing") || Directory.Exists("D:\\"))return 1;try{File.Create("D:\\file");return 2;}catch(NotSupportedException){}return 255;}
#if ORIGINAL_FILES_SAMPLE
 public static int Original(){
  BasicFileSystemExample.Program.Main();
  string a=File.ReadAllText("D:\\sampleFile.txt"),b=File.ReadAllText("D:\\sampleFile2.txt"),c=File.ReadAllText("E:\\sampleFileUSB.txt");
  string prefix="This is the start./r/n",suffix="/n/nThis is the End.";
  if(a.Length<prefix.Length+suffix.Length || a!=b || b!=c)return 1;
  for(int i=0;i<prefix.Length;i++)if(a[i]!=prefix[i])return 3;
  for(int i=0;i<suffix.Length;i++)if(a[a.Length-suffix.Length+i]!=suffix[i])return 4;
  if(File.GetAttributes("E:\\sampleFileUSB.txt")!=FileAttributes.ReadOnly)return 2;
  File.SetAttributes("E:\\sampleFileUSB.txt",FileAttributes.Normal);
  File.Delete("D:\\sampleFile.txt");File.Delete("D:\\sampleFile2.txt");File.Delete("E:\\sampleFileUSB.txt");return 255;
 }
#endif
}
