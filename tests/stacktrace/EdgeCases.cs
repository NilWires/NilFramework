using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
namespace StackTraceTests;
public static class EdgeCases
{
    [DllImport("nilframework",EntryPoint="model_trace_collect",CallingConvention=CallingConvention.Cdecl)]static extern void Collect();
    [DllImport("nilframework",EntryPoint="model_trace_pressure",CallingConvention=CallingConvention.Cdecl)]static extern int Pressure();
    [DllImport("nilframework",EntryPoint="model_trace_unpressure",CallingConvention=CallingConvention.Cdecl)]static extern void Release();
    private static bool Has(string text,string part){for(int i=0;i<=text.Length-part.Length;i++){int j=0;while(j<part.Length && text[i+j]==part[j])j++;if(j==part.Length)return true;}return false;}
    [MethodImpl(MethodImplOptions.NoInlining)]static Exception Produce(){try{throw new Exception("retained");}catch(Exception error){return error;}}
    [MethodImpl(MethodImplOptions.NoInlining)]static string? ReadLater(Exception error)=>error.StackTrace;
    public static int Retained(){var error=Produce();Collect();var trace=ReadLater(error);if(trace==null || !Has(trace,"EdgeCases.Produce") || Has(trace,"EdgeCases.ReadLater"))return 1;Collect();return trace==error.StackTrace?255:2;}
    public static int NoPdb(){var error=Produce();var trace=error.StackTrace;return trace!=null && Has(trace,"EdgeCases.Produce") && Has(trace,"IL_") && !Has(trace,":line ")?255:1;}
    public static int CaptureOom(){
        var original=new InvalidOperationException("kept");
        if(Pressure()!=0)return 1;
        try{try{throw original;}catch(InvalidOperationException actual){if(!ReferenceEquals(actual,original) || actual.StackTrace!=null || actual.Message!="kept")return 2;}}
        finally{Release();}
        try{throw original;}catch(InvalidOperationException actual){Collect();if(!ReferenceEquals(actual,original) || actual.StackTrace==null)return 3;}
        return 255;
    }
}
