using System;
using System.Threading;
public static class AtomicCases {
 public static int Baseline()=>255;
 sealed class Box {public int Value;}
 static int value;
 public static int Run(){
  int n=int.MaxValue;if(Interlocked.Increment(ref n)!=int.MinValue || n!=int.MinValue)return 1;
  if(Interlocked.Decrement(ref n)!=int.MaxValue || n!=int.MaxValue)return 2;
  int[] edges={int.MinValue,-1,0,1,int.MaxValue};
  foreach(int initial in edges)foreach(int replacement in edges){n=initial;if(Interlocked.Exchange(ref n,replacement)!=initial || n!=replacement)return 3;
   foreach(int compare in edges){n=initial;if(Interlocked.CompareExchange(ref n,replacement,compare)!=initial || n!=(initial==compare?replacement:initial))return 4;}}
  value=10;var box=new Box{Value=20};var array=new int[]{30};
  if(Interlocked.Increment(ref value)!=11 || Interlocked.Decrement(ref box.Value)!=19 || Interlocked.Exchange(ref array[0],40)!=30 || array[0]!=40)return 5;
  try{Box? absent=null;Interlocked.Increment(ref absent!.Value);return 6;}catch(NullReferenceException){}
  try{Interlocked.Exchange(ref array[3],0);return 7;}catch(IndexOutOfRangeException){}
  return 255;
 }
}
