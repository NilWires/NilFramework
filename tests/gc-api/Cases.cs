using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NilFramework.Interop;
namespace GcApiTests;
public delegate int Callback(int value);
public struct Payload {public string Text;public int Value;}
public sealed class Receiver {public int Value;public int Apply(int value)=>Value+value;}
public sealed class CollectingReceiver {public int Value;public int Apply(int value){GC.Collect();return Value+value;}}
public static class Cases
{
 [DllImport("nilframework",EntryPoint="hex_test_gc_used",CallingConvention=CallingConvention.Cdecl)]private static extern int Used();
 [DllImport("nilframework",EntryPoint="hex_test_gc_count",CallingConvention=CallingConvention.Cdecl)]private static extern int Count();
 [DllImport("nilframework",EntryPoint="hex_test_gc_free",CallingConvention=CallingConvention.Cdecl)]private static extern uint Free();
 [DllImport("nilframework",EntryPoint="hex_test_gc_callback",CallingConvention=CallingConvention.Cdecl)]private static extern int Invoke(int token,int value);
 private static void Check(bool value){if(!value)throw new InvalidOperationException("GC API assertion");}
 public static int Roots()
 {
  var receiver=new Receiver{Value=37};Callback callback=receiver.Apply;
  var payload=new Payload{Text=new string('x',16),Value=19};object box=payload;
  var values=new Payload[2];values[1]=payload;ref Payload alias=ref Select(values);
  int count=Count();GC.Collect();GC.Collect();
  Check(Count()>=count+2 && callback(5)==42 && receiver.Value==37);
  Check(((Payload)box).Value==19 && ((Payload)box).Text.Length==16 && alias.Text[0]=='x');
  alias.Value=23;GC.Collect();Check(values[1].Value==23 && payload.Value==19);
  return 255;
 }
 [MethodImpl(MethodImplOptions.NoInlining)]private static ref Payload Select(Payload[] values)=>ref values[1];
 [MethodImpl(MethodImplOptions.NoInlining)]private static int Garbage()
 {
  var bytes=new byte[256];bytes[255]=42;var text=new string('g',32);
  return bytes[255]+text.Length;
 }
 public static int Reclaim()
 {
  GC.Collect();int baseline=Used();int sum=0;
  for(int i=0;i<8;i++)sum+=Garbage();
  int before=Used();GC.Collect();int after=Used();
  Check(sum==8*74 && before>=baseline+2048 && after<=baseline+64);
  return 255;
 }
 public static int Handler()
 {
  var error=new InvalidOperationException(new string('e',17));
  try{throw error;}catch(InvalidOperationException caught){GC.Collect();Check(caught==error && caught.Message.Length==17);}
  finally{GC.Collect();}
  Check(error.Message[0]=='e');return 255;
 }
 [MethodImpl(MethodImplOptions.NoInlining)]private static void ThrowOriginal()=>throw new InvalidOperationException(new string('u',19));
 public static int Unwind()
 {
  try{try{ThrowOriginal();}finally{GC.Collect();}}
  catch(InvalidOperationException error){Check(error.Message.Length==19 && error.Message[0]=='u');return 255;}
  return 0;
 }
 public static int NativeApi()
 {
  int baseline=Count();uint free=nanoFramework.Runtime.Native.GC.Run(false);
  Check(free>0 && free<32768 && free==Free() && Count()>baseline);
  int count=Count();try{nanoFramework.Runtime.Native.GC.Run(true);return 0;}catch(NotSupportedException){}
  Check(Count()==count);
  // The refusal creates an exception/message; the literal message is a
  // context-lifetime root. Establish the stable baseline after that allocation.
  free=nanoFramework.Runtime.Native.GC.Run(false);Check(free==Free());
  for(int i=0;i<32;i++)Check(nanoFramework.Runtime.Native.GC.Run(false)==free);
  return 255;
 }
 [MethodImpl(MethodImplOptions.NoInlining)]private static NativeCallback Register()=>NativeCallback.Register<Callback>(new CollectingReceiver{Value=37}.Apply);
 public static int Callbacks()
 {
  var registration=Register();GC.Collect();int token=registration.Token;
  // Only the registry's strong handle retains the receiver after Register returns.
  Check(registration.IsRegistered && Invoke(token,5)==42);
  registration.Dispose();GC.Collect();
  Check(!registration.IsRegistered && Invoke(token,5)==-1);
  return 255;
 }
}
