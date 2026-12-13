namespace NilFramework.Samples;
public static class ReferenceReturnCases
{
    private static ref int Identity(ref int value) => ref value;
    private static ref T Generic<T>(ref T value) => ref value;
    private static ref int Heap(int a) => ref new HeapNode(a,null).Value;
    private static ref int Array(int a,int b) => ref new int[] {a,b}[1];
    private static ref int Finally(int a,int b)
    {
        var values=new int[] {a,b};
        try { return ref values[0]; }
        finally { _=new HeapNode(7,null); }
    }
    public static int LocalRefReturn(int a,int b) { ref int value=ref Identity(ref a); value+=b; return a; }
    public static int HeapRefReturn(int a,int b) { ref int value=ref Heap(a); _=new HeapNode(9,null); value+=b; return value; }
    public static int ArrayRefReturn(int a,int b) { ref int value=ref Array(a,b); _=new HeapNode(7,null); value+=a; return value; }
    public static int FinallyRefReturn(int a,int b) { ref int value=ref Finally(a,b); _=new HeapNode(8,null); value+=b; return value; }
    public static int GenericRefReturn(int a,int b)
    {
        var original=new HeapNode(a,null);
        ref HeapNode value=ref Generic(ref original);
        value=new HeapNode(b,value);
        _=new HeapNode(5,null);
        return original.Value+original.Next!.Value;
    }
}
