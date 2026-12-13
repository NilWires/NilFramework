using System;using Windows.Storage.Devices;
namespace SdCardTests;
public static class Original {
 public static int Run(){NilFramework.Diagnostics.DebugLog.Clear();try{try{global::MountDevices.Program.Main();return 1;}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")return 2;}if(!SDCard.IsMounted)return 3;
#if DEBUG
 var chars=new char[1024];int n=NilFramework.Diagnostics.DebugLog.Read(chars,0,chars.Length);string text=new string(chars,0,n);if(!text.Contains("Folder ->D:\\root") || text.Contains("Failed to mount") || NilFramework.Diagnostics.DebugLog.DroppedCharacters!=0)return 4;
#endif
 }finally{if(SDCard.IsMounted)SDCard.Unmount();}NilFramework.Diagnostics.DebugLog.Clear();return 255;}
}
