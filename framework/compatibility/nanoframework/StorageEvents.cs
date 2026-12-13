using System;using System.IO;
namespace nanoFramework.System.IO;
public delegate void RemovableDeviceEventHandler(object sender,RemovableDriveEventArgs e);
public class RemovableDriveEventArgs:EventArgs {
 public enum RemovableDeviceEvent {Inserted=0,Removed=1}
 public DriveInfo Drive{get;}public RemovableDeviceEvent Event{get;}
 internal RemovableDriveEventArgs(DriveInfo drive,RemovableDeviceEvent kind){Drive=drive;Event=kind;}
}
public static class StorageEventManager {
 private static RemovableDeviceEventHandler inserted,removed;private static DriveInfo[] snapshots;private static bool bridged;private static global::Windows.Storage.RemovableDeviceEventHandler bridge;
 private static void Prepare(){if(bridged)return;var drives=DriveInfo.GetDrives();var cache=new DriveInfo[3];for(int i=0;i<drives.Length;i++){var d=drives[i];int index=d.Name[0]-'D';if((uint)index<3 && d.DriveType==DriveType.Removable)cache[index]=d;}var preparedBridge=new global::Windows.Storage.RemovableDeviceEventHandler(Dispatch);global::Windows.Storage.StorageEventManager.SubscribePair(preparedBridge);bridge=preparedBridge;snapshots=cache;bridged=true;}
 private static void Subscribe(bool insertion,RemovableDeviceEventHandler value){if(value==null)return;var next=(RemovableDeviceEventHandler)Delegate.Combine(insertion?inserted:removed,value);Prepare();if(insertion)inserted=next;else removed=next;}
 private static void Unsubscribe(bool insertion,RemovableDeviceEventHandler value){var current=insertion?inserted:removed;if(value==null || current==null)return;var next=(RemovableDeviceEventHandler)Delegate.Remove(current,value);if(next==null && (insertion?removed:inserted)==null){global::Windows.Storage.StorageEventManager.UnsubscribePair(bridge);bridged=false;bridge=null;snapshots=null;}if(insertion)inserted=next;else removed=next;}
 public static event RemovableDeviceEventHandler RemovableDeviceInserted {add{Subscribe(true,value);}remove{Unsubscribe(true,value);}}
 public static event RemovableDeviceEventHandler RemovableDeviceRemoved {add{Subscribe(false,value);}remove{Unsubscribe(false,value);}}
 private static void Dispatch(object sender,global::Windows.Storage.RemovableDeviceEventArgs e){int index=e.Path[0]-'D';if((uint)index>=3)throw new IOException("Invalid removable drive notification.");bool insertion=e.Event==global::Windows.Storage.RemovableDeviceEventArgs.RemovableDeviceEvent.Inserted;var drive=insertion?new DriveInfo(e.Path):snapshots[index];if(drive==null || drive.DriveType!=DriveType.Removable)throw new IOException("Missing removable-drive snapshot.");if(insertion)snapshots[index]=drive;else snapshots[index]=null;var callback=insertion?inserted:removed;if(callback!=null)callback(null,new RemovableDriveEventArgs(drive.Snapshot(),insertion?RemovableDriveEventArgs.RemovableDeviceEvent.Inserted:RemovableDriveEventArgs.RemovableDeviceEvent.Removed));}
}
