using System;
namespace EmptyTests;
public struct RefValue {public object? Value;}
public static class Cases {
 public static int Run(){int score=0;var a=Array.Empty<int>();if(a.Length==0&&object.ReferenceEquals(a,Array.Empty<int>()))score|=1;if(!object.ReferenceEquals((object)a,Array.Empty<long>()))score|=2;var b=Array.Empty<RefValue>();if(b.Length==0&&object.ReferenceEquals(b,Array.Empty<RefValue>()))score|=4;if(Array.Empty<nuint>().Length==0&&Array.Empty<string>().Length==0)score|=8;try{int x=a[0];return x;}catch(IndexOutOfRangeException){score|=16;}GC.SuppressFinalize(a);bool rejected=false;try{GC.SuppressFinalize(null!);}catch(ArgumentNullException e){rejected=e.ParamName=="obj";}if(rejected)score|=32;return score==63?255:score;}
}
