using System;
using System.Runtime.InteropServices;
using NilFramework.Scheduling;
namespace nanoFramework.Runtime.Events;
public delegate void CustomEventPostedEventHandler(object sender,CustomEventArgs e);
public class CustomEventArgs : EventArgs {
 public ushort Data1 {get;}
 public uint Data2 {get;}
 internal CustomEventArgs(ushort a,uint b){Data1=a;Data2=b;}
}
public static class CustomEvent {
 private static int token;
 private static CustomEventPostedEventHandler? handlers;
 private static int Check(int n){if(n==-6)throw new NotSupportedException("No native event provider installed.");if(n<0)throw new InvalidOperationException("Native event adapter failed.");return n;}
 public static event CustomEventPostedEventHandler CustomEventPosted {
  add {
   if(value==null)return;var next=handlers+value;
   if(handlers==null){
    Scheduler.PrepareNativeEvents();var pump=new Scheduler.NativePump(Dispatch);
    int h=Check(Open());if(h==0)throw new InvalidOperationException("Invalid native event token.");
    token=h;handlers=next;Scheduler.NativeEventService=pump;
   }else handlers=next;
  }
  remove {
   if(value==null || handlers==null)return;var next=handlers-value;
   if(next==null){Check(Close(token));token=0;handlers=null;Scheduler.NativeEventService=null;}else handlers=next;
  }
 }
 private static bool Dispatch(){
  var snapshot=handlers;if(snapshot==null)return false;
  int first;uint second;int n=Check(Poll(token,out first,out second));if(n==0)return false;
  if((uint)first>65535 || n!=1)throw new InvalidOperationException("Invalid native event payload.");
  snapshot(null,new CustomEventArgs((ushort)first,second));return true;
 }
 [DllImport("nilframework",EntryPoint="hex_custom_event_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open();
 [DllImport("nilframework",EntryPoint="hex_custom_event_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int handle);
 [DllImport("nilframework",EntryPoint="hex_custom_event_poll",CallingConvention=CallingConvention.Cdecl)]static extern int Poll(int handle,out int first,out uint second);
}
