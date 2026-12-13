using System;using System.Runtime.InteropServices;using NilFramework.Scheduling;using Windows.Storage;using nanoFramework.Runtime.Events;
namespace StorageEventTests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="storage_model_post",CallingConvention=CallingConvention.Cdecl)]static extern int Post(int volume,int kind,int isr);
 [DllImport("nilframework",EntryPoint="event_model_post",CallingConvention=CallingConvention.Cdecl)]static extern int Custom(int first,uint second);
 [DllImport("nilframework",EntryPoint="hex_storage_event_dropped",CallingConvention=CallingConvention.Cdecl)]static extern int Dropped();
 [DllImport("nilframework",EntryPoint="storage_model_pressure",CallingConvention=CallingConvention.Cdecl)]static extern void Pressure();
 [DllImport("nilframework",EntryPoint="storage_model_unpressure",CallingConvention=CallingConvention.Cdecl)]static extern void Unpressure();
 [DllImport("nilframework",EntryPoint="storage_model_pressure_after_poll",CallingConvention=CallingConvention.Cdecl)]static extern void PressureAfterPoll();
 private static int seen,customSeen;private static string last;private static bool bad;
 private static void Observe(object sender,RemovableDeviceEventArgs e){if(sender!=null || (e.Path!="D:" && e.Path!="E:" && e.Path!="F:"))bad=true;seen++;last=e.Path;}
 private static void CustomObserve(object sender,CustomEventArgs e){if(sender!=null || e.Data1!=17 || e.Data2!=99)bad=true;customSeen++;}
 private sealed class Temporary {private int count;public void Changed(object sender,RemovableDeviceEventArgs e){Observe(sender,e);if(++count==2){StorageEventManager.RemovableDeviceInserted-=Changed;StorageEventManager.RemovableDeviceRemoved-=Changed;}}}
 private static void InstallTemporary(){var value=new Temporary();StorageEventManager.RemovableDeviceInserted+=value.Changed;StorageEventManager.RemovableDeviceRemoved+=value.Changed;}
 public static int Retention(){seen=0;bad=false;InstallTemporary();GC.Collect();if(Post(0,1,1)!=1 || Post(1,2,0)!=1)return 1;if(Scheduler.RunOnce(2)!=2 || seen!=2 || last!="E:" || bad)return 2;if(Post(0,1,0)!=-4 || Scheduler.RunOnce(1)!=0)return 3;return 255;}
 public static int Fairness(){seen=customSeen=0;bad=false;StorageEventManager.RemovableDeviceInserted+=Observe;CustomEvent.CustomEventPosted+=CustomObserve;try{Post(0,1,1);Post(2,1,1);Custom(17,99);Custom(17,99);GC.Collect();if(Scheduler.RunOnce(4)!=4 || seen!=2 || customSeen!=2 || last!="F:" || bad)return 1;}finally{StorageEventManager.RemovableDeviceInserted-=Observe;CustomEvent.CustomEventPosted-=CustomObserve;}return 255;}
 private static void Throwing(object sender,RemovableDeviceEventArgs e){throw new ApplicationException("storage-event");}
 public static int Errors(){seen=0;StorageEventManager.RemovableDeviceInserted+=Throwing;StorageEventManager.RemovableDeviceRemoved+=Observe;try{Post(0,1,1);Post(0,2,1);try{Scheduler.RunOnce(1);return 1;}catch(ApplicationException e){if(e.Message!="storage-event")return 2;}if(Scheduler.RunOnce(1)!=1 || seen!=1)return 3;}finally{StorageEventManager.RemovableDeviceInserted-=Throwing;StorageEventManager.RemovableDeviceRemoved-=Observe;}return 255;}
 public static int Overflow(){seen=0;int before=Dropped();StorageEventManager.RemovableDeviceInserted+=Observe;try{for(int i=0;i<16;i++)if(Post(i%3,1,i%2)!=1)return 1;if(Post(0,1,1)!=-9 || Dropped()!=before+1)return 2;if(Scheduler.RunOnce(16)!=16 || seen!=16 || Scheduler.RunOnce(1)!=0)return 3;}finally{StorageEventManager.RemovableDeviceInserted-=Observe;}return 255;}
 public static int Unavailable(){for(int i=0;i<8;i++){try{StorageEventManager.RemovableDeviceInserted+=Observe;return 1;}catch(NotSupportedException){}}customSeen=0;CustomEvent.CustomEventPosted+=CustomObserve;try{Custom(17,99);if(Scheduler.RunOnce(1)!=1 || customSeen!=1)return 2;}finally{CustomEvent.CustomEventPosted-=CustomObserve;}return 255;}
 public static int Oom(){RemovableDeviceEventHandler callback=Observe;try{Pressure();try{StorageEventManager.RemovableDeviceInserted+=callback;return 1;}catch(OutOfMemoryException){}}finally{Unpressure();}if(Post(0,1,0)!=-4)return 2;seen=0;StorageEventManager.RemovableDeviceInserted+=callback;try{Post(0,1,1);try{PressureAfterPoll();try{Scheduler.RunOnce(1);return 3;}catch(OutOfMemoryException){}}finally{Unpressure();}if(seen!=0)return 41;if(Scheduler.RunOnce(1)!=0)return 42;Post(0,1,0);if(Scheduler.RunOnce(1)!=1 || seen!=1)return 5;}finally{StorageEventManager.RemovableDeviceInserted-=callback;}return 255;}
#if !BINARY_STORAGE_EVENTS
 private static bool Idle()=>false;
 public static int RegistryCapacity(){var registrations=new Scheduler.NativeRegistration[4];for(int i=0;i<4;i++){registrations[i]=Scheduler.ReserveNative(Idle);Scheduler.ActivateNative(registrations[i]);}try{Scheduler.ReserveNative(Idle);return 1;}catch(InvalidOperationException){}Scheduler.ReleaseNative(registrations[0]);var replacement=Scheduler.ReserveNative(Idle);try{Scheduler.ReleaseNative(registrations[0]);return 2;}catch(InvalidOperationException){}Scheduler.ReleaseNative(replacement);for(int i=1;i<4;i++)Scheduler.ReleaseNative(registrations[i]);StorageEventManager.RemovableDeviceInserted+=Observe;StorageEventManager.RemovableDeviceInserted-=Observe;return 255;}
#endif
#if ORIGINAL_STORAGE_EVENTS
 public static int Original(){seen=0;bad=false;NilFramework.Diagnostics.DebugLog.Clear();try{global::RemovableDeviceEvent.Program.Main();return 1;}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")return 2;}StorageEventManager.RemovableDeviceInserted+=Observe;StorageEventManager.RemovableDeviceRemoved+=Observe;try{if(Post(0,1,1)!=1 || Post(1,2,1)!=1 || Scheduler.RunOnce(2)!=2 || seen!=2 || last!="E:" || bad)return 3;
#if DEBUG
 var chars=new char[512];int n=NilFramework.Diagnostics.DebugLog.Read(chars,0,chars.Length);string text=new string(chars,0,n);if(!text.Contains("\"D:\" inserted.") || !text.Contains("\"E:\" removed.") || NilFramework.Diagnostics.DebugLog.DroppedCharacters!=0)return 4;
#endif
 }finally{StorageEventManager.RemovableDeviceInserted-=Observe;StorageEventManager.RemovableDeviceRemoved-=Observe;}NilFramework.Diagnostics.DebugLog.Clear();return 255;}
#endif
}
