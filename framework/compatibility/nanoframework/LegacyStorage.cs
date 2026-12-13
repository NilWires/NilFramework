using System;using System.IO;using Windows.Storage.Streams;using Windows.Storage.Search;
namespace Windows.Storage {
 public enum CreationCollisionOption {GenerateUniqueName=0,ReplaceExisting=1,FailIfExists=2,OpenIfExists=3}
 public enum FileAttributes {Normal=0,ReadOnly=1,Directory=16,Archive=32,Temporary=256,LocallyIncomplete=512}
 public interface IStorageItem {FileAttributes Attributes{get;}DateTime DateCreated{get;}string Name{get;}string Path{get;}void Rename(string desiredName);}
 public interface IStorageFolder:IStorageItem {}
 public interface IStorageFile:IStorageItem {string ContentType{get;}string FileType{get;}}
 internal static class StoragePaths {
  internal static int LastDot(string text){for(int i=text.Length-1;i>=0;i--)if(text[i]=='.')return i;return -1;}
  internal static string Child(string parent,string name,bool relative){if(name==null)throw new ArgumentNullException(nameof(name));if(name.Length==0)throw new ArgumentException("Empty item name.");if(name[0]=='/' || name[0]=='\\')throw new ArgumentException("Rooted item name.");for(int i=0;i<name.Length;i++)if(name[i]==':' || name[i]=='\0' || !relative && DirectoryNative.Separator(name[i]))throw new ArgumentException("Invalid item name.");return DirectoryNative.Child(parent,name);}
  internal static string Rename(string path,string name){int root=DirectoryNative.RootLength(path);if(path.Length<=root)throw new IOException("A mounted root cannot be renamed.");int n=path.Length;while(n>root && !DirectoryNative.Separator(path[n-1]))n--;return Child(path.Substring(0,n),name,false);}
  internal static int Attributes(string path){var bytes=DirectoryNative.PathBytes(path);int result=FileNative.Attributes(bytes,bytes.Length,0,0);if(result!=-13)FileNative.Check(result);return result;}
  internal static void Require(string path,bool directory){int a=Attributes(path);if(a==-13){if(directory)throw new DirectoryNotFoundException();throw new FileNotFoundException();}if(((a&16)!=0)!=directory)throw new IOException("Unexpected storage item kind.");}
  internal static string Candidate(string parent,string name,CreationCollisionOption option){if((uint)option>3)throw new ArgumentOutOfRangeException(nameof(option));string path=Child(parent,name,false);if(option!=CreationCollisionOption.GenerateUniqueName || Attributes(path)==-13)return path;int dot=StoragePaths.LastDot(name);if(dot<=0)dot=name.Length;for(int i=2;i<=256;i++){string next=Child(parent,name.Substring(0,dot)+"("+i.ToString()+")"+name.Substring(dot),false);if(Attributes(next)==-13)return next;}throw new IOException("Unique item name limit exceeded.");}
 }
 public static class KnownFolders {public static StorageFolder RemovableDevices=>new StorageFolder(1);public static StorageFolder InternalDevices=>new StorageFolder(2);}
 public sealed class StorageFolder:IStorageFolder {
  private string path;private readonly int known;
  internal StorageFolder(int known){this.known=known;path="";}internal StorageFolder(string path){this.path=path;}
  private void Regular(){if(known!=0)throw new NotSupportedException("This operation requires a mounted volume folder.");StoragePaths.Require(path,true);}
  public string Path=>path;public string Name=>known==1?"Removable Storage Devices":known==2?"Internal Storage Devices":DirectoryNative.Name(path);
  public FileAttributes Attributes=>FileAttributes.Directory;public DateTime DateCreated=>throw new NotSupportedException("Creation timestamps are outside the installed filesystem contract.");
  public string DisplayName=>"";public string DisplayType=>"";public string FolderRelativeId=>"";
  public StorageFile CreateFile(string desiredName)=>CreateFile(desiredName,CreationCollisionOption.FailIfExists);
  public StorageFile CreateFile(string desiredName,CreationCollisionOption options){Regular();string target=StoragePaths.Candidate(path,desiredName,options);var result=new StorageFile(target);FileMode mode=options==CreationCollisionOption.ReplaceExisting?FileMode.Create:options==CreationCollisionOption.OpenIfExists?FileMode.OpenOrCreate:FileMode.CreateNew;using(var stream=new FileStream(target,mode,System.IO.FileAccess.Write)){}return result;}
  public StorageFolder CreateFolder(string desiredName)=>CreateFolder(desiredName,CreationCollisionOption.FailIfExists);
  public StorageFolder CreateFolder(string desiredName,CreationCollisionOption options){Regular();string target=StoragePaths.Candidate(path,desiredName,options);int a=StoragePaths.Attributes(target);var result=new StorageFolder(target);if(a!=-13){if((a&16)==0 || options==CreationCollisionOption.FailIfExists)throw new IOException("Storage item already exists.");if(options==CreationCollisionOption.ReplaceExisting)Directory.Delete(target,true);else return result;}Directory.CreateDirectory(target);return result;}
  public StorageFolder GetFolder(string name){Regular();string target=StoragePaths.Child(path,name,true);StoragePaths.Require(target,true);return new StorageFolder(target);}
  public StorageFolder[] GetFolders(){if(known!=0){string[] roots=known==1?new string[]{"D:\\","E:\\"}:new string[]{"I:\\"};var found=new StorageFolder[roots.Length];int count=0;for(int i=0;i<roots.Length;i++){int a=StoragePaths.Attributes(roots[i]);if(a!=-13 && (a&16)!=0)found[count++]=new StorageFolder(roots[i]);}var result=new StorageFolder[count];Array.Copy(found,result,count);return result;}Regular();string[] names=Directory.GetDirectories(path);var folders=new StorageFolder[names.Length];for(int i=0;i<names.Length;i++)folders[i]=new StorageFolder(names[i]);return folders;}
  public StorageFile[] GetFiles()=>GetFiles(CommonFileQuery.DefaultQuery,0,uint.MaxValue);
  public StorageFile[] GetFiles(CommonFileQuery query)=>GetFiles(query,0,uint.MaxValue);
  public StorageFile[] GetFiles(CommonFileQuery query,uint startIndex,uint maxItemsToRetrieve){Regular();if(query!=CommonFileQuery.DefaultQuery)throw new ArgumentException("Only DefaultQuery is supported.");string[] names=Directory.GetFiles(path);uint available=startIndex>=(uint)names.Length?0:(uint)names.Length-startIndex;uint count=maxItemsToRetrieve<available?maxItemsToRetrieve:available;var files=new StorageFile[(int)count];for(int i=0;i<files.Length;i++)files[i]=new StorageFile(names[(int)startIndex+i]);return files;}
  public bool IsCommonFileQuerySupported(CommonFileQuery query)=>query==CommonFileQuery.DefaultQuery;
  public void Delete(){Regular();Directory.Delete(path);}
  public void Rename(string desiredName){Regular();string target=StoragePaths.Rename(path,desiredName);Directory.Move(path,target);path=target;}
 }
 public sealed class StorageFile:IStorageFile {
  private string path;internal StorageFile(string path){this.path=path;}
  public string Path=>path;public string Name=>DirectoryNative.Name(path);public FileAttributes Attributes=>FileAttributes.Normal;
  public DateTime DateCreated=>throw new NotSupportedException("Creation timestamps are outside the installed filesystem contract.");
  public string ContentType=>"";public string DisplayName=>"";public string DisplayType=>"";public string FolderRelativeId=>"";public bool IsAvailable=>File.Exists(path);
  public string FileType {get{string name=Name;int dot=StoragePaths.LastDot(name);return name.Substring(dot+1);}}
  public static StorageFile GetFileFromPath(string path){StoragePaths.Require(path,false);return new StorageFile(path);}
  public void Delete(){StoragePaths.Require(path,false);File.Delete(path);}
  public void Rename(string desiredName){string target=StoragePaths.Rename(path,desiredName);File.Move(path,target);path=target;}
 }
 public static class FileIO {
  private static string Path(IStorageFile file){if(file==null)throw new ArgumentNullException(nameof(file));StoragePaths.Require(file.Path,false);return file.Path;}
  public static string ReadText(IStorageFile file)=>File.ReadAllText(Path(file));
  public static void WriteText(IStorageFile file,string contents)=>File.WriteAllText(Path(file),contents);
  public static void WriteBytes(IStorageFile file,byte[] buffer)=>File.WriteAllBytes(Path(file),buffer);
  public static IBuffer ReadBuffer(IStorageFile file){byte[] data=File.ReadAllBytes(Path(file));var buffer=new ByteBuffer((uint)data.Length);Array.Copy(data,buffer.data,data.Length);buffer.Length=(uint)data.Length;return buffer;}
  public static void WriteBuffer(IStorageFile file,IBuffer buffer){var value=ByteBuffer.Require(buffer);byte[] bytes=new byte[(int)value.Length];Array.Copy(value.data,bytes,bytes.Length);WriteBytes(file,bytes);}
 }
}
namespace Windows.Storage.Search {public enum CommonFileQuery {DefaultQuery,OrderByName,OrderByTitle,OrderByMusicProperties,OrderBySearchRank,OrderByDate}}
