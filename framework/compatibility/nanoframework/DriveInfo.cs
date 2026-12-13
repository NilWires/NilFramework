using System;using System.Runtime.InteropServices;using System.Text;
namespace System.IO;
public class DriveNotFoundException:IOException {public DriveNotFoundException():base("Drive not found."){}public DriveNotFoundException(string message):base(message){}}
public enum DriveType {Unknown=0,NoRootDirectory=1,Removable=2,Fixed=3,Network=4,CDRom=5,Ram=6}
public sealed class DriveInfo {
 private readonly int letter;
 public DriveType DriveType{get;set;}public string Name{get;set;}public long TotalSize{get;set;}
 private static int Check(int status){if(status==-6)throw new NotSupportedException("No volume-metadata BSP is installed.");if(status==-13)throw new DriveNotFoundException();if(status<0)throw new IOException("Volume metadata failed.");return status;}
 public DriveInfo(string driveName){if(driveName==null)throw new ArgumentNullException(nameof(driveName));if(driveName.Length<1 || driveName.Length>3 || driveName.Length>=2 && driveName[1]!=':' || driveName.Length==3 && driveName[2]!='\\' && driveName[2]!='/')throw new ArgumentException("Expected a drive letter.");int c=driveName[0];if(c>='a' && c<='z')c-=32;if(c<'A' || c>'Z')throw new ArgumentException("Expected a drive letter.");letter=c;Name=new string((char)c,1)+":\\";Refresh();}
 private DriveInfo(int letter,int type,long size){this.letter=letter;Name=new string((char)letter,1)+":\\";DriveType=(DriveType)type;TotalSize=size;}
 internal DriveInfo Snapshot()=>new DriveInfo(letter,(int)DriveType,TotalSize);
 public override string ToString()=>Name;
 public void Refresh(){Check(Lookup(letter,out int kind,out long size));DriveType=(DriveType)kind;TotalSize=size;}
 public static DriveInfo[] GetDrives(){var items=new DriveInfo[26];int count=0;for(;count<=26;count++){int result=Check(Get(count,out int c,out int kind,out long size));if(result==0)break;items[count]=new DriveInfo(c,kind,size);}var resultArray=new DriveInfo[count];Array.Copy(items,resultArray,count);return resultArray;}
 public static string[] GetFileSystems(){var values=new string[8];var bytes=new byte[32];var encoding=new UTF8Encoding(false,true);int count=0;for(;count<=8;count++){int n=Check(FileSystem(count,bytes,bytes.Length));if(n==0)break;values[count]=encoding.GetString(bytes,0,n);}var result=new string[count];Array.Copy(values,result,count);return result;}
 public static void MountRemovableVolumes()=>throw new NotSupportedException("Mount removable volumes explicitly through their configured SDCard BSP.");
 public void Format(string fileSystem,uint parameter)=>throw new NotSupportedException("Formatting is outside this volume metadata capability.");
 [DllImport("nilframework",EntryPoint="hex_volume_get",CallingConvention=CallingConvention.Cdecl)]static extern int Get(int index,out int letter,out int type,out long bytes);
 [DllImport("nilframework",EntryPoint="hex_volume_lookup",CallingConvention=CallingConvention.Cdecl)]static extern int Lookup(int letter,out int type,out long bytes);
 [DllImport("nilframework",EntryPoint="hex_volume_filesystem",CallingConvention=CallingConvention.Cdecl)]static extern int FileSystem(int index,byte[] name,int capacity);
}
