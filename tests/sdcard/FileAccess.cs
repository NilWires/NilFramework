using System;using System.IO;using System.Runtime.InteropServices;using Windows.Storage.Devices;
namespace SdCardTests;
public static class FileAccessOriginal {
 [DllImport("nilframework",EntryPoint="sd_model_mounts",CallingConvention=CallingConvention.Cdecl)]static extern int Mounts();
 public static int Run(){int before=Mounts();NilFramework.Diagnostics.DebugLog.Clear();try{try{global::FileAccess.Program.Main();return 1;}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")return 2;}if(SDCard.IsMounted || Mounts()!=before+1 || File.Exists("D:\\newname.txt") || Directory.Exists("D:\\"))return 3;}finally{if(SDCard.IsMounted)SDCard.Unmount();}NilFramework.Diagnostics.DebugLog.Clear();return 255;}
}
