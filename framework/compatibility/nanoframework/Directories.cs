using System;using System.Text;using System.Runtime.InteropServices;
namespace System.IO;
public class DirectoryNotFoundException : IOException {public DirectoryNotFoundException():base("Directory not found."){}public DirectoryNotFoundException(string message):base(message){}}
internal static class DirectoryNative {
 internal static int Check(int status){if(status==-6)throw new NotSupportedException("Directory provider is not installed.");if(status==-13)throw new DirectoryNotFoundException();if(status<0)throw new IOException("Directory operation failed.");return status;}
 internal static bool Separator(char c)=>c=='/' || c=='\\';
 internal static int RootLength(string path)=>path.Length>=3 && path[1]==':' && Separator(path[2])?3:path.Length>0 && path[0]=='/'?1:0;
 internal static byte[] PathBytes(string path){var bytes=FileNative.PathBytes(path);int root=RootLength(path);if(root==0)throw new NotSupportedException("Directory operations require a configured rooted path.");int start=root;for(int i=root;i<=path.Length;i++)if(i==path.Length || Separator(path[i])){int count=i-start;if(count==1 && path[start]=='.' || count==2 && path[start]=='.' && path[start+1]=='.')throw new ArgumentException("Dot path segments are outside this profile.");start=i+1;}return bytes;}
 internal static string Child(string parent,string name){string result=parent+(Separator(parent[parent.Length-1])?"":RootLength(parent)==3?"\\":"/")+name;PathBytes(result);return result;}
 internal static string Name(string path){int root=RootLength(path),end=path.Length;while(end>root && Separator(path[end-1]))end--;if(end==root)return path.Substring(0,root);int start=end;while(start>root && !Separator(path[start-1]))start--;return path.Substring(start,end-start);}
 [DllImport("nilframework",EntryPoint="hex_directory_open",CallingConvention=CallingConvention.Cdecl)]internal static extern int Open(byte[] path,int count);
 [DllImport("nilframework",EntryPoint="hex_directory_next",CallingConvention=CallingConvention.Cdecl)]internal static extern int Next(int token,byte[] buffer,int capacity,out int kind);
 [DllImport("nilframework",EntryPoint="hex_directory_close",CallingConvention=CallingConvention.Cdecl)]internal static extern int Close(int token);
 [DllImport("nilframework",EntryPoint="hex_directory_create",CallingConvention=CallingConvention.Cdecl)]internal static extern int Create(byte[] path,int count);
 [DllImport("nilframework",EntryPoint="hex_directory_remove",CallingConvention=CallingConvention.Cdecl)]internal static extern int Remove(byte[] path,int count);
 [DllImport("nilframework",EntryPoint="hex_directory_move",CallingConvention=CallingConvention.Cdecl)]internal static extern int Move(byte[] source,int sourceCount,byte[] target,int targetCount,int directory);
}
public static partial class Directory {
 public static DirectoryInfo CreateDirectory(string path){var bytes=DirectoryNative.PathBytes(path);var info=new DirectoryInfo(path);DirectoryNative.Check(DirectoryNative.Create(bytes,bytes.Length));return info;}
 private static string[] Entries(string path,int wanted){var bytes=DirectoryNative.PathBytes(path);var buffer=new byte[256];var found=new string[16];int count=0;int token=DirectoryNative.Check(DirectoryNative.Open(bytes,bytes.Length));
  try{int visited=0;for(;;){int kind,n=DirectoryNative.Check(DirectoryNative.Next(token,buffer,buffer.Length,out kind));if(n==0)break;if(++visited>1024)throw new IOException("Directory enumeration exceeds 1024 entries.");if(kind!=wanted)continue;if(count==256)throw new IOException("Directory enumeration exceeds 256 matching entries.");if(count==found.Length){var larger=new string[found.Length*2];Array.Copy(found,larger,count);found=larger;}found[count++]=DirectoryNative.Child(path,Encoding.UTF8.GetString(buffer,0,n));}}
  finally{DirectoryNative.Check(DirectoryNative.Close(token));}
  if(count==found.Length)return found;var result=new string[count];Array.Copy(found,result,count);return result;
 }
 public static string[] GetFiles(string path)=>Entries(path,0);public static string[] GetDirectories(string path)=>Entries(path,1);
 public static void Delete(string path)=>Delete(path,false);
 public static void Delete(string path,bool recursive){var bytes=DirectoryNative.PathBytes(path);if(!recursive){DirectoryNative.Check(DirectoryNative.Remove(bytes,bytes.Length));return;}
  int root=DirectoryNative.RootLength(path),end=path.Length;while(end>root && DirectoryNative.Separator(path[end-1]))end--;if(end==root)throw new IOException("Recursive deletion of a mounted root is forbidden.");
  // Enumerate and encode the entire bounded tree before the first mutation.
  // The BSP must serialize clients and exclude symlinks, as for directory moves.
  var names=new string[256];var encoded=new byte[256][];var folders=new bool[256];var depths=new byte[256];names[0]=path;encoded[0]=bytes;folders[0]=true;int count=1;
  for(int i=0;i<count;i++){if(!folders[i])continue;string[] files=GetFiles(names[i]),dirs=GetDirectories(names[i]);if(files.Length+dirs.Length>256-count)throw new IOException("Recursive deletion exceeds 256 items.");if(dirs.Length!=0 && depths[i]==16)throw new IOException("Recursive deletion exceeds 16 levels.");for(int j=0;j<files.Length+dirs.Length;j++){bool directory=j>=files.Length;string child=directory?dirs[j-files.Length]:files[j];names[count]=child;encoded[count]=DirectoryNative.PathBytes(child);folders[count]=directory;depths[count]=(byte)(depths[i]+1);count++;}}
  for(int i=count-1;i>=0;i--){if(folders[i])DirectoryNative.Check(DirectoryNative.Remove(encoded[i],encoded[i].Length));else FileNative.Check(FileNative.Delete(encoded[i],encoded[i].Length));}
 }
 public static void Move(string sourceDirName,string destDirName){var source=DirectoryNative.PathBytes(sourceDirName);var target=DirectoryNative.PathBytes(destDirName);DirectoryNative.Check(DirectoryNative.Move(source,source.Length,target,target.Length,1));}
}
public static partial class File {
 public static void Move(string sourceFileName,string destFileName){var source=DirectoryNative.PathBytes(sourceFileName);var target=DirectoryNative.PathBytes(destFileName);int status=DirectoryNative.Move(source,source.Length,target,target.Length,0);if(status==-13)throw new FileNotFoundException();DirectoryNative.Check(status);}
}
public abstract class FileSystemInfo {
 protected string path;
 protected FileSystemInfo(string path){DirectoryNative.PathBytes(path);this.path=path;}
 public string FullName=>path;public string Name=>DirectoryNative.Name(path);public abstract bool Exists {get;}
 public FileAttributes Attributes {get=>File.GetAttributes(path);set=>File.SetAttributes(path,value);}
 public abstract void Delete();public override string ToString()=>path;
}
public sealed class DirectoryInfo : FileSystemInfo {
 public DirectoryInfo(string path):base(path){}
 public override bool Exists=>Directory.Exists(path);
 public void Create()=>Directory.CreateDirectory(path);public override void Delete()=>Directory.Delete(path);public void Delete(bool recursive)=>Directory.Delete(path,recursive);
 public DirectoryInfo[] GetDirectories(){var names=Directory.GetDirectories(path);var result=new DirectoryInfo[names.Length];for(int i=0;i<names.Length;i++)result[i]=new DirectoryInfo(names[i]);return result;}
 public void MoveTo(string destination){DirectoryNative.PathBytes(destination);Directory.Move(path,destination);path=destination;}
}
