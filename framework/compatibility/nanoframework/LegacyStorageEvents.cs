using System;using System.Runtime.InteropServices;using NilFramework.Scheduling;
namespace Windows.Storage;
public delegate void RemovableDeviceEventHandler(object sender,RemovableDeviceEventArgs e);
public class RemovableDeviceEventArgs:EventArgs {
 public enum RemovableDeviceEvent {Inserted=0,Removed=1}
 public string Path {get;}public RemovableDeviceEvent Event {get;}
 internal RemovableDeviceEventArgs(string path,RemovableDeviceEvent deviceEvent){Path=path;Event=deviceEvent;}
}
public static class StorageEventManager {
 private static RemovableDeviceEventHandler inserted,removed;private static int token;private static Scheduler.NativeRegistration registration;
 private static int Check(int status){if(status==-6)throw new NotSupportedException("No storage event BSP is installed.");if(status<0)throw new InvalidOperationException("Storage event operation failed.");return status;}
 private static void EnsureOpen(){if(token!=0)return;var reserved=Scheduler.ReserveNative(new Scheduler.NativePump(Dispatch));int acquired=0;try{acquired=Check(Open());if(acquired==0)throw new InvalidOperationException("Invalid storage event handle.");token=acquired;registration=reserved;Scheduler.ActivateNative(reserved);}catch{if(acquired>0)Close(acquired);token=0;registration=null;Scheduler.ReleaseNative(reserved);throw;}}
 private static void Subscribe(bool insertion,RemovableDeviceEventHandler value){if(value==null)return;var next=(RemovableDeviceEventHandler)Delegate.Combine(insertion?inserted:removed,value);EnsureOpen();if(insertion)inserted=next;else removed=next;}
 private static void Unsubscribe(bool insertion,RemovableDeviceEventHandler value){var current=insertion?inserted:removed;if(value==null || current==null)return;var next=(RemovableDeviceEventHandler)Delegate.Remove(current,value);if(next==null && (insertion?removed:inserted)==null){Check(Close(token));Scheduler.ReleaseNative(registration);registration=null;token=0;}if(insertion)inserted=next;else removed=next;}
 public static event RemovableDeviceEventHandler RemovableDeviceInserted {add{Subscribe(true,value);}remove{Unsubscribe(true,value);}}
 public static event RemovableDeviceEventHandler RemovableDeviceRemoved {add{Subscribe(false,value);}remove{Unsubscribe(false,value);}}
 // Pair updates prepare both delegate lists before changing either subscription.
 internal static void SubscribePair(RemovableDeviceEventHandler value){if(value==null)throw new ArgumentNullException(nameof(value));var nextInserted=(RemovableDeviceEventHandler)Delegate.Combine(inserted,value);var nextRemoved=(RemovableDeviceEventHandler)Delegate.Combine(removed,value);EnsureOpen();inserted=nextInserted;removed=nextRemoved;}
 internal static void UnsubscribePair(RemovableDeviceEventHandler value){if(value==null)return;var nextInserted=(RemovableDeviceEventHandler)Delegate.Remove(inserted,value);var nextRemoved=(RemovableDeviceEventHandler)Delegate.Remove(removed,value);if(nextInserted==null && nextRemoved==null && token!=0){Check(Close(token));Scheduler.ReleaseNative(registration);registration=null;token=0;}inserted=nextInserted;removed=nextRemoved;}
 private static bool Dispatch(){int volume,kind,n=Check(Poll(token,out volume,out kind));if(n==0)return false;if(n!=1 || (uint)volume>2 || (kind!=1 && kind!=2))throw new InvalidOperationException("Invalid storage event payload.");var callback=kind==1?inserted:removed;if(callback!=null)callback(null,new RemovableDeviceEventArgs(volume==0?"D:":volume==1?"E:":"F:",kind==1?RemovableDeviceEventArgs.RemovableDeviceEvent.Inserted:RemovableDeviceEventArgs.RemovableDeviceEvent.Removed));return true;}
 [DllImport("nilframework",EntryPoint="hex_storage_event_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open();
 [DllImport("nilframework",EntryPoint="hex_storage_event_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int token);
 [DllImport("nilframework",EntryPoint="hex_storage_event_poll",CallingConvention=CallingConvention.Cdecl)]static extern int Poll(int token,out int volume,out int kind);
}
