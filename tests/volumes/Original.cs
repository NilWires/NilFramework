using System;using System.Runtime.InteropServices;using NilFramework.Scheduling;
namespace VolumeTests;
public static class Original {
 [DllImport("nilframework",EntryPoint="volume_model_cleanup_card",CallingConvention=CallingConvention.Cdecl)]static extern int Cleanup();
 public static int Run(){NilFramework.Diagnostics.DebugLog.Clear();try{try{global::MountExample.Program.Main();return 1;}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")return 2;}if(System.IO.DriveInfo.GetDrives().Length!=2 || Scheduler.RunOnce(1)!=1)return 3;if(Cleanup()!=0 || Scheduler.RunOnce(1)!=1 || System.IO.DriveInfo.GetDrives().Length!=1)return 4;
#if DEBUG
 var chars=new char[2048];int n=NilFramework.Diagnostics.DebugLog.Read(chars,0,chars.Length);string text=new string(chars,0,n);if(!text.Contains("Card Mounted") || !text.Contains("Card inserted - Event:Inserted Path:D:\\") || !text.Contains("Card removed - Event:Removed Path:D:\\") || text.Contains("Card failed") || NilFramework.Diagnostics.DebugLog.DroppedCharacters!=0)return 5;
#endif
 }finally{Cleanup();}NilFramework.Diagnostics.DebugLog.Clear();return 255;}
}
