using System;
using System.Threading;
using System.Runtime.InteropServices;
using nanoFramework.Runtime.Events;
using NilFramework.Scheduling;
namespace NativeEventTests;
public static class Cases {
 [DllImport("nilframework",EntryPoint="event_model_post",CallingConvention=CallingConvention.Cdecl)]static extern int Post(int first,uint second);
 [DllImport("nilframework",EntryPoint="hex_custom_event_dropped",CallingConvention=CallingConvention.Cdecl)]static extern int Dropped();
 private sealed class Listener {internal int Count;internal uint Sum;internal void Handle(object sender,CustomEventArgs e){if(sender!=null)throw new Exception();Count++;Sum+=e.Data1+e.Data2;}}
 public static int Queue(){var listener=new Listener();CustomEventPostedEventHandler callback=listener.Handle;
  CustomEvent.CustomEventPosted+=callback;GC.Collect();
  if(Post(65535,uint.MaxValue)!=1 || listener.Count!=0)return 1;
  if(Scheduler.RunOnce(1)!=1 || listener.Count!=1 || listener.Sum!=65534)return 2;
  for(int i=0;i<16;i++)if(Post(i,(uint)i)!=1)return 3;
  int before=Dropped();if(Post(99,99)!=-9 || Dropped()!=before+1)return 4;
  if(Scheduler.RunOnce(8)!=8 || Scheduler.RunOnce(8)!=8 || listener.Count!=17)return 5;
  CustomEvent.CustomEventPosted-=callback;if(Post(1,2)!=-4)return 6;
  CustomEvent.CustomEventPosted+=callback;Post(2,3);CustomEvent.CustomEventPosted-=callback;
  CustomEvent.CustomEventPosted+=callback;if(Scheduler.RunOnce()!=0 || listener.Count!=17)return 7;
  Post(4,5);Scheduler.RunOnce();CustomEvent.CustomEventPosted-=callback;
  return listener.Count==18 && listener.Sum==65783?255:8;
 }
 private static int delivered;
 private static void Throwing(object sender,CustomEventArgs e){delivered++;throw new InvalidOperationException("handler");}
 private static void Good(object sender,CustomEventArgs e){delivered++;}
 private static void Reenter(object sender,CustomEventArgs e){try{Scheduler.RunOnce();throw new Exception();}catch(InvalidOperationException){delivered++;}}
 public static int Failures(){delivered=0;CustomEvent.CustomEventPosted+=Throwing;CustomEvent.CustomEventPosted+=Good;Post(1,1);
  try{Scheduler.RunOnce();return 1;}catch(InvalidOperationException){}
  if(delivered!=1)return 2;CustomEvent.CustomEventPosted-=Throwing;Post(2,2);if(Scheduler.RunOnce()!=1 || delivered!=2)return 3;
  CustomEvent.CustomEventPosted-=Good;CustomEvent.CustomEventPosted+=Reenter;Post(1,2);Scheduler.RunOnce();CustomEvent.CustomEventPosted-=Reenter;
  if(delivered!=3 || Scheduler.RunOnce()!=0)return 4;
  return 255;
 }
 private static int ticks;
 public static int Fairness(){ticks=0;delivered=0;CustomEvent.CustomEventPosted+=Good;
  using(var timer=new Timer(_=>{ticks++;Post(1,1);},null,0,0)){
   Post(1,1);Scheduler.RunOnce(1);Scheduler.RunOnce(1);if(delivered<1 || ticks<1)return 1;
  }
  CustomEvent.CustomEventPosted-=Good;return 255;
 }
 public static int Unavailable(){try{CustomEvent.CustomEventPosted+=Good;return 1;}catch(NotSupportedException){}return 255;}
#if ORIGINAL_NATIVE_EVENTS
 public static int Original(){
  NilFramework.Diagnostics.DebugLog.Clear();
  try{NativeEvents.Program.Main();return 1;}catch(NotSupportedException){}
  if(Post(1111,2222)!=1 || Scheduler.RunOnce()!=1)return 2;
  var chars=new char[100];int n=NilFramework.Diagnostics.DebugLog.Read(chars,0,chars.Length);
  string expected="Custom event received. Data1: 1111 Data2: 2222.\r\n";
  if(n!=expected.Length)return 100+n;
  for(int i=0;i<n;i++)if(chars[i]!=expected[i])return 1000+i*256+chars[i];return 255;
 }
#endif
}
