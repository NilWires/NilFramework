using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
public static class WeakCases {
 [DllImport("nilframework",EntryPoint="model_trace_collect",CallingConvention=CallingConvention.Cdecl)]static extern void Collect();
 [DllImport("nilframework",EntryPoint="model_weak_oom",CallingConvention=CallingConvention.Cdecl)]static extern int Oom();
 sealed class Node {public object? Next;public int Value;}
 static object? strong;
 [MethodImpl(MethodImplOptions.NoInlining)]static WeakReference Dead(){var node=new Node{Value=37};node.Next=node;return new WeakReference(node);}
 [MethodImpl(MethodImplOptions.NoInlining)]static WeakReference Live(){strong=new Node{Value=41};return new WeakReference(strong);}
 [MethodImpl(MethodImplOptions.NoInlining)]static bool Read(WeakReference weak){object? target=weak.Target;weak.Target=null;Collect();return target is Node && ((Node)target).Value==41;}
 [MethodImpl(MethodImplOptions.NoInlining)]static bool Round(){var weak=Dead();Collect();return !weak.IsAlive && weak.Target==null;}
 public static int Run(){
  var empty=new WeakReference(null);if(empty.IsAlive || empty.Target!=null)return 1;
  var dead=Dead();Collect();if(dead.IsAlive || dead.Target!=null)return 2;
  var live=Live();Collect();if(!live.IsAlive || !ReferenceEquals(live.Target,strong))return 3;
  strong=null;if(!Read(live))return 4;Collect();if(live.IsAlive)return 5;
  live.Target=live;Collect();if(!ReferenceEquals(live.Target,live))return 6;live.Target=null;
  live.Target="literal";Collect();if((string?)live.Target!="literal")return 7;live.Target=null;
  for(int i=0;i<100;i++)if(!Round())return 8;
  return Oom()==255?255:9;
 }
 public static int Trace(){try{throw new Exception("both");}catch(Exception error){var weak=new WeakReference(error);Collect();return weak.IsAlive && error.StackTrace!=null?255:1;}}
}
