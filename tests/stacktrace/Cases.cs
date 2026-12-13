using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
namespace StackTraceTests;
public sealed class Failure:InvalidOperationException {public Failure(string message,Exception inner):base(message,inner){}}
public static class Cases
{
    public static int Baseline()=>new Exception("baseline").Message=="baseline"?255:1;
    [DllImport("nilframework",EntryPoint="model_trace_collect",CallingConvention=CallingConvention.Cdecl)]static extern void Collect();
    [DllImport("nilframework",EntryPoint="model_trace_records",CallingConvention=CallingConvention.Cdecl)]static extern int Records();
    private static string? saved;
    private static int Find(string text,string part){for(int i=0;i<=text.Length-part.Length;i++){int j=0;while(j<part.Length && text[i+j]==part[j])j++;if(j==part.Length)return i;}return -1;}
    private static bool Has(string text,string part)=>Find(text,part)>=0;
    [MethodImpl(MethodImplOptions.NoInlining)]static void Leaf(){throw new InvalidOperationException("leaf");}
    [MethodImpl(MethodImplOptions.NoInlining)]static void Middle(){Leaf();}
    public static int Nested(){
        var fresh=new Exception("fresh");if(fresh.StackTrace!=null)return 1;
        try{Middle();return 2;}catch(InvalidOperationException error){
            string? trace=error.StackTrace;if(trace==null)return 3;
            int leaf=Find(trace,"Cases.Leaf"),middle=Find(trace,"Cases.Middle"),outer=Find(trace,"Cases.Nested");
            if(leaf<0 || middle<=leaf || outer<=middle || !Has(trace,"IL_"))return 4;
            Collect();if(error.Message!="leaf" || error.StackTrace!=trace || Records()!=1)return 5;
        }
        var inner=new Exception("inner");string message="user message";
        try{throw new Failure(message,inner);}catch(Failure error){
            Collect();if(!ReferenceEquals(error.InnerException,inner) || !ReferenceEquals(error.Message,message) || error.StackTrace==null)return 6;
        }
        return 255;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]static void Preserve(){try{Leaf();}catch(Exception error){saved=error.StackTrace;throw;}}
    [MethodImpl(MethodImplOptions.NoInlining)]static void ThrowAgain(Exception error){throw error;}
    [MethodImpl(MethodImplOptions.NoInlining)]static void Reset(){try{Leaf();}catch(Exception error){ThrowAgain(error);}}
    public static int Rethrow(){
        try{Preserve();return 1;}catch(Exception error){Collect();if(saved==null || error.StackTrace!=saved)return 2;}
        saved=null;
        try{Reset();return 3;}catch(Exception error){string? trace=error.StackTrace;if(trace==null || !Has(trace,"Cases.ThrowAgain") || Has(trace,"Cases.Leaf"))return 4;}
        return 255;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]static int NullLeaf(){int[]? values=null;return values!.Length;}
    private static bool Filter(Exception original){
        string? before=original.StackTrace;
        try{throw new Exception("filter");}catch(Exception other){Collect();if(other.StackTrace==null)return false;}
        return before!=null && before==original.StackTrace && Has(before,"Cases.Leaf");
    }
    public static int NativeAndFilters(){
        try{NullLeaf();return 1;}catch(NullReferenceException error){Collect();if(error.StackTrace==null || !Has(error.StackTrace,"Cases.NullLeaf"))return 2;}
        try{Middle();return 3;}catch(Exception error)when(Filter(error)){if(error.StackTrace==null || !Has(error.StackTrace,"Cases.Middle"))return 4;}
        return 255;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]static void Recursive(int depth){if(depth==0)Leaf();else Recursive(depth-1);}
    public static int Truncation(){try{Recursive(24);return 1;}catch(Exception error){string? trace=error.StackTrace;if(trace==null || !Has(trace,"Cases.Leaf") || !Has(trace,"additional frames omitted"))return 2;}return 255;}
    [MethodImpl(MethodImplOptions.NoInlining)]static bool One(){try{Leaf();}catch(Exception error){return error.StackTrace!=null && Has(error.StackTrace,"Cases.One");}return false;}
    public static int Soak(){
        for(int i=0;i<200;i++){if(!One())return 1;Collect();if(Records()!=0)return 2;}
        return 255;
    }
}
