using System;
namespace System.Threading;
public static class Interlocked {
 public static int Increment(ref int location)=>throw new NotSupportedException("Atomic compiler profile required.");
 public static int Decrement(ref int location)=>throw new NotSupportedException("Atomic compiler profile required.");
 public static int Exchange(ref int location1,int value)=>throw new NotSupportedException("Atomic compiler profile required.");
 public static int CompareExchange(ref int location1,int value,int comparand)=>throw new NotSupportedException("Atomic compiler profile required.");
}
