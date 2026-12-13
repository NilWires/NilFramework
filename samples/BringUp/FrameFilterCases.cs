namespace NilFramework.Samples;
public static class FrameFilterCases
{
    private static bool Depth(ExceptionTrace trace,int depth) { trace.Value=trace.Value*10+depth; _=new HeapNode(depth,null); return depth==2; }
    private static int Recursive(ExceptionTrace trace,int depth,int a)
    {
        if (depth==0) { Leaf(trace,a); return 0; }
        try { return Recursive(trace,depth-1,a); }
        catch (InvalidOperationException) when (Depth(trace,depth)) { trace.Value+=100; return depth; }
        finally { trace.Value=trace.Value*10+depth; }
    }
    public static int RecursiveFrames(int a,int b) { var trace=new ExceptionTrace(); int result=Recursive(trace,3,a); return trace.Value+result+b; }
    private static bool NestedError(ExceptionTrace trace)
    {
        trace.Value=trace.Value*10+1;
        try { throw new ApplicationException("filter"); }
        finally { trace.Value=trace.Value*10+9; }
    }
    public static int NestedFilterUnwind(int a,int b)
    {
        var trace=new ExceptionTrace();
        try { Middle(trace,a); }
        catch (Exception) when (NestedError(trace)) { return -1; }
        catch (Exception e) { return trace.Value+e.Message.Length+b; }
        return 0;
    }
    private static void Leaf(ExceptionTrace trace,int a)
    {
        try { throw new InvalidOperationException(new string((char)a,3)); }
        finally { trace.Value=trace.Value*10+3; _=new HeapNode(a,null); }
    }
    private static void Middle(ExceptionTrace trace,int a)
    {
        try { Leaf(trace,a); }
        finally { trace.Value=trace.Value*10+4; }
    }
    private static bool Choose(ExceptionTrace trace,int a,bool fail)
    {
        trace.Value=trace.Value*10+1;
        _=new HeapNode(a,null);
        if (fail) throw new ApplicationException("filter");
        return (a&1)==0;
    }
    public static int FrameOrder(int a,int b)
    {
        var trace=new ExceptionTrace();
        try { Middle(trace,a); }
        catch (InvalidOperationException) when (Choose(trace,a,false)) { trace.Value=trace.Value*10+5; }
        catch (Exception) { trace.Value=trace.Value*10+6; }
        return trace.Value+b;
    }
    public static int FrameFilterError(int a,int b)
    {
        var trace=new ExceptionTrace();
        try { Middle(trace,a); }
        catch (Exception) when (Choose(trace,a,true)) { return -1; }
        catch (Exception e) { return trace.Value+e.Message.Length+b; }
        return 0;
    }
    public static int CapturedLocal(int a,int b)
    {
        var trace=new ExceptionTrace(); int local=a;
        try { Leaf(trace,a); }
        catch (Exception) when ((local=local+b)==a+b) { return local+trace.Value; }
        return -1;
    }
    public static int ReplacedDuringUnwind(int a,int b)
    {
        var trace=new ExceptionTrace();
        try {
            try { Leaf(trace,a); }
            finally { trace.Value=trace.Value*10+4; if ((a&1)!=0) throw new ApplicationException("replacement"); }
        }
        catch (InvalidOperationException) when (Choose(trace,a,false)) { return trace.Value+b; }
        catch (Exception e) { return trace.Value+e.Message.Length+b; }
        return 0;
    }
    public static int StaticFrameFilter(int a,int b)
    {
        try { return BadInitialization.Value; }
        catch (TypeInitializationException e) when (e.InnerException!.Message.Length==4) { return a+b; }
    }
}
