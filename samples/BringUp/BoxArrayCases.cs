namespace NilFramework.Samples;
public struct EmptyValue { }
public static class BoxArrayCases
{
    private static object MakeReading(int a,int b) => new ReadingValue(a,new HeapNode(b,null));
    public static int BoxedInterface(int a,int b)
    {
        object boxed=MakeReading(a,b); _=new HeapNode(7,null);
        var reading=(IReading)boxed; int first=reading.Read(3); int second=reading.Read(5);
        ReadingValue copy=(ReadingValue)boxed; copy.Value=0;
        return ((ReadingValue)boxed).Value+first+second;
    }
    public static int BoxedDisposable(int a,int b)
    {
        var trace=new ExceptionTrace();
        IDisposable value=new DisposableValue(trace,b);
        using (value) { trace.Value+=a; _=new HeapNode(8,null); }
        return trace.Value;
    }
    public static int ValueTypeTest(int a,int b)
    {
        object value=(a&1)==0 ? (object)new Point(a,b) : a;
        if (value is Point point) return point.X+point.Y;
        return (int)value-b;
    }
    private static T Cast<T>(object value) => (T)value;
    private static object Wrap<T>(T value) => value!;
    public static int BoxInteger(int a,int b) { object value=a; _=new HeapNode(b,null); return Cast<int>(value)+b; }
    public static int BoxPrimitiveTypes(int a,int b)
    {
        object value=(byte)a; int result=Cast<byte>(value);
        try { result+=(int)value; } catch (InvalidCastException) { result+=10; }
        object character=(char)b; return result+Cast<char>(character);
    }
    public static int BoxStruct(int a,int b)
    {
        object value=Wrap(new Point(a,b)); Point first=Cast<Point>(value); first.X+=3;
        _=new HeapNode(8,null); Point second=Cast<Point>(value);
        return first.X+first.Y+second.X-second.Y;
    }
    public static int BoxStructReferences(int a,int b)
    {
        object value=Wrap(new RefPair(new HeapNode(a,null),new HeapNode(b,null)));
        _=new HeapNode(9,null); RefPair pair=Cast<RefPair>(value);
        return pair.Left.Value+pair.Right.Value;
    }
    public static int BoxReferenceIdentity(int a,int b)
    {
        var node=new HeapNode(a,null); object same=Wrap(node);
        return ((object)node==same ? 10 : 0)+Cast<HeapNode>(same).Value+b;
    }
    public static int UnboxNull(int a,int b)
    {
        object? value=null;
        try { return (int)value!; } catch (NullReferenceException) { return a+b+3; }
    }
    public static int StructArray(int a,int b)
    {
        var values=new Point[3]; values[0]=new Point(a,b); values[1]=values[0]; values[1].X+=4;
        return values[0].X+values[1].X+values[0].Y;
    }
    public static int StructArrayReferences(int a,int b)
    {
        var values=new RefPair[2]; values[0]=new RefPair(new HeapNode(a,null),new HeapNode(b,null));
        values[1]=values[0]; values[0]=default;
        _=new HeapNode(9,null); return values[1].Left.Value-values[1].Right.Value;
    }
    private static ref RefPair Element(RefPair[] values,int index) => ref values[index];
    public static int StructArrayRefReturn(int a,int b)
    {
        ref RefPair pair=ref Element(new RefPair[] {new RefPair(new HeapNode(a,null),new HeapNode(b,null))},0);
        _=new HeapNode(8,null); pair.Left=new HeapNode(3,pair.Left);
        return pair.Left.Value+pair.Left.Next!.Value+pair.Right.Value;
    }
    public static int EmptyStructArray(int a,int b) { var values=new EmptyValue[a&7]; return values.Length+b; }
}
public struct ReadingValue : IReading
{
    public int Value; public HeapNode Node;
    public ReadingValue(int value,HeapNode node) { Value=value; Node=node; }
    public int Read(int delta) { Value+=delta; _=new HeapNode(9,null); return Value+Node.Value; }
}
public struct DisposableValue : IDisposable
{
    private ExceptionTrace trace; private int amount;
    public DisposableValue(ExceptionTrace trace,int amount) { this.trace=trace; this.amount=amount; }
    public void Dispose() { _=new HeapNode(7,null); trace.Value+=amount; }
}
