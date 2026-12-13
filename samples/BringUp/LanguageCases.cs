namespace NilFramework.Samples;

public interface IReading { int Read(int delta); }
public class Reading : IReading
{
    public HeapNode Node;
    public Reading(int value) { Node = new HeapNode(value, null); }
    public virtual int Read(int delta) => Node.Value + delta;
}
public sealed class ScaledReading : Reading
{
    public HeapNode Extra;
    public ScaledReading(int a, int b) : base(a) { Extra = new HeapNode(b,null); }
    public override int Read(int delta) => base.Read(delta) + Extra.Value;
}
public sealed class SensorException : Exception
{
    public int Code;
    public HeapNode Details;
    public SensorException(int code, string message) : base(message) { Code = code; Details = new HeapNode(code,null); }
}
public static class LanguageCases
{
    public static int DefaultUserException(int a,int b)
    {
        try { throw new DefaultFailure(); }
        catch (Exception e) { return e.Message.Length+a+b; }
    }
    public static int StaticByRef(int a,int b)
    {
        StaticState.Starts=20; Change(ref StaticState.Starts,a);
        int result=StaticState.Starts+b; StaticState.Starts=1; return result;
    }
    public static int InterfaceCasts(int a,int b)
    {
        object item = new ScaledReading(a,b);
        var reading = item as IReading;
        return reading!.Read(3);
    }
    public static int NewVirtualSlot(int a,int b)
    {
        Reading r = new HiddenOverride(a);
        return r.Read(b);
    }
    private static bool Filter(ExceptionTrace trace,int a,bool fail)
    {
        trace.Value = trace.Value * 10 + 1;
        _ = new HeapNode(a,null);
        if (fail) throw new ApplicationException("filter failed");
        return (a & 1) == 0;
    }
    public static int FilterOrder(int a,int b)
    {
        var trace = new ExceptionTrace();
        try {
            try { throw new InvalidOperationException("original"); }
            finally { trace.Value = trace.Value*10+2; }
        }
        catch (InvalidOperationException) when (Filter(trace,a,false)) { trace.Value = trace.Value*10+3; }
        catch (Exception e) { trace.Value = trace.Value*10+e.Message.Length; }
        return trace.Value + b;
    }
    public static int FilterThrows(int a,int b)
    {
        var trace = new ExceptionTrace();
        try { throw new SensorException(a,"original"); }
        catch (SensorException) when (Filter(trace,a,true)) { return -1; }
        catch (SensorException e) { return trace.Value + e.Code + e.Message.Length + b; }
    }
    public static int Casts(int a,int b)
    {
        object item = (a&1)==0 ? new Reading(a) : new ScaledReading(a,b);
        Reading? r = item as Reading;
        try { return ((ScaledReading)item).Extra.Value + r!.Node.Value; }
        catch (InvalidCastException) { return r!.Node.Value + b; }
    }
    public static int UsingCleanup(int a,int b)
    {
        var trace = new ExceptionTrace();
        try { using var resource = new TraceResource(trace,b); if ((a&1)==0) throw new Exception("x"); trace.Value += a; }
        catch (Exception) { trace.Value += 100; }
        return trace.Value;
    }
    private static void Change(ref int value, int delta) { _ = new HeapNode(delta,null); value += delta; }
    private static void Replace(ref HeapNode value, int next) { value = new HeapNode(next,value); }
    public static int ByRefLocal(int a,int b) { Change(ref a,b); return a; }
    public static int ByRefField(int a,int b)
    {
        var node = new HeapNode(a,null);
        Change(ref node.Value,b);
        return node.Value;
    }
    public static int ByRefArray(int a,int b)
    {
        var values = new int[] { a,b };
        Change(ref values[0],b);
        return values[0] + values[1];
    }
    public static int ByRefReference(int a,int b)
    {
        var value = new HeapNode(a,null);
        Replace(ref value,b);
        _ = new HeapNode(4,null);
        return value.Value + value.Next!.Value;
    }
    public static int StaticInitialization(int a, int b)
    {
        int first = StaticState.Node.Value;
        StaticState.Node = new HeapNode(a + b,null);
        _ = new HeapNode(8,null);
        int result = first + StaticState.Node.Value + StaticState.Starts;
        StaticState.Node = new HeapNode(17,null);
        return result;
    }
    public static int StaticFailure(int a,int b)
    {
        int count = 0;
        try { _ = FailedState.Value; }
        catch (TypeInitializationException e) { count += e.InnerException!.Message.Length; }
        try { _ = FailedState.Value; }
        catch (TypeInitializationException e) { count += e.InnerException!.Message.Length; }
        return count + a + b;
    }
    public static int InheritedFields(int a, int b)
    {
        Reading r = new ScaledReading(a,b);
        _ = new HeapNode(8,null);
        return r.Node.Value + b;
    }
    public static int VirtualDispatch(int a, int b)
    {
        Reading r = (a & 1) == 0 ? new Reading(a) : new ScaledReading(a,b);
        return r.Read(b);
    }
    public static int InterfaceDispatch(int a, int b)
    {
        IReading r = (a & 1) == 0 ? new Reading(a) : new ScaledReading(a,b);
        return r.Read(b);
    }
    public static int UserException(int a,int b)
    {
        try { throw new SensorException(a,new string((char)b,3)); }
        catch (SensorException e) { _ = new HeapNode(7,null); return e.Code + e.Details.Value + e.Message.Length; }
    }
    public static int UserExceptionBase(int a,int b)
    {
        try { throw new SensorException(a,"fault"); }
        catch (Exception e) { return e.Message.Length + b; }
    }
}
public sealed class TraceResource : IDisposable
{
    private ExceptionTrace trace; private int amount;
    public TraceResource(ExceptionTrace trace,int amount) { this.trace=trace; this.amount=amount; }
    public void Dispose() { _ = new HeapNode(amount,null); trace.Value += amount; }
}
public class DefaultFailureBase : Exception { public DefaultFailureBase() : base() { } }
public sealed class DefaultFailure : DefaultFailureBase { }
public class HiddenReading : Reading
{
    public HiddenReading(int a) : base(a) { }
    public new virtual int Read(int delta) => delta+100;
}
public sealed class HiddenOverride : HiddenReading
{
    public HiddenOverride(int a) : base(a) { }
    public override int Read(int delta) => delta+200;
}
public static class StaticState
{
    public static int Starts;
    public static HeapNode Node;
    static StaticState() { Starts++; Node = new HeapNode(17,null); }
}
public static class FailedState
{
    public static int Value;
    static FailedState() { throw new InvalidOperationException("init"); }
}
public struct Point
{
    public int X, Y;
    public Point(int x,int y) { X=x; Y=y; }
    public void Move(int d) { X += d; Y -= d; }
}
public static class StructCases
{
    public static int StaticStructReferences(int a,int b)
    {
        StructState.Pair=new RefPair(new HeapNode(a,null),new HeapNode(b,null));
        _ = new HeapNode(5,null);
        UpdateInPlace(ref StructState.Pair,13);
        return StructState.Pair.Left.Value+StructState.Pair.Right.Value+StructState.Pair.Right.Next!.Value;
    }
    private static RefPair Update(RefPair p,int value) { p.Left = new HeapNode(value,p.Left); _ = new HeapNode(1,null); return p; }
    private static void UpdateInPlace(ref RefPair p,int value) { p.Right = new HeapNode(value,p.Right); _ = new HeapNode(2,null); }
    public static int StructReferences(int a,int b)
    {
        var pair = new RefPair(new HeapNode(a,null),new HeapNode(b,null));
        RefPair copy=Update(pair,5);
        UpdateInPlace(ref pair,7);
        _ = new HeapNode(8,null);
        return pair.Left.Value+pair.Right.Value+pair.Right.Next!.Value+copy.Left.Value+copy.Left.Next!.Value+copy.Right.Value;
    }
    public static int NestedStructReferences(int a,int b)
    {
        var holder=new StructHolder(); holder.Pair = new RefPair(new HeapNode(a,null),new HeapNode(b,null));
        UpdateInPlace(ref holder.Pair,11);
        _ = new HeapNode(7,null);
        return holder.Pair.Left.Value+holder.Pair.Right.Value+holder.Pair.Right.Next!.Value;
    }
    private static Point Copy(Point p,int d) { p.Move(d); return p; }
    private static void Mutate(ref Point p,int d) { _ = new HeapNode(d,null); p.Move(d); }
    public static int ValueCopy(int a,int b)
    {
        Point original = new Point(a,b);
        Point copy = Copy(original,3);
        return original.X + original.Y + copy.X - copy.Y;
    }
    public static int StructByRef(int a,int b)
    {
        Point p = default;
        p.X = a; p.Y = b;
        Mutate(ref p,5);
        return p.X - p.Y;
    }
}
public struct RefPair
{
    public HeapNode Left,Right;
    public RefPair(HeapNode left,HeapNode right) { Left=left; Right=right; }
}
public sealed class StructHolder { public RefPair Pair; }
public static class StructState { public static RefPair Pair; }
public static class GenericCases
{
    public static int GenericReferenceStruct(int a,int b)
    {
        var box=new Box<RefPair>(new RefPair(new HeapNode(a,null),new HeapNode(b,null)));
        _ = new HeapNode(4,null);
        RefPair pair=Identity(box.Get());
        return pair.Left.Value-pair.Right.Value;
    }
    public static int GenericVirtual(int a,int b)
    {
        GenericReading<HeapNode> reading = new NodeReading(new HeapNode(a,null),b);
        return reading.Get().Value;
    }
    public static int GenericClasses(int a,int b)
    {
        var numbers = new Box<int>(a);
        var nodes = new Box<HeapNode>(new HeapNode(b,null));
        _ = new HeapNode(7,null);
        return numbers.Get() + nodes.Get().Value;
    }
    public static int GenericStatics(int a,int b)
    {
        GenericState<int>.Value = a;
        GenericState<HeapNode>.Value = b;
        return GenericState<int>.Value - GenericState<HeapNode>.Value;
    }
    private static T Identity<T>(T value) => value;
    private static T Relay<T>(T value) => Identity(value);
    private static void Swap<T>(ref T a,ref T b) { T t = a; a = b; b = t; }
    public static int GenericIntegers(int a,int b) { Swap(ref a,ref b); return Identity(a) - Relay(b); }
    public static int GenericReferences(int a,int b)
    {
        var first = new HeapNode(a,null); var second = new HeapNode(b,null);
        Swap(ref first,ref second);
        return Identity(first).Value - Relay(second).Value;
    }
    public static int GenericStruct(int a,int b)
    {
        Point p = Identity(new Point(a,b));
        return p.X + p.Y;
    }
}
public sealed class Box<T>
{
    public T Value;
    public Box(T value) { Value = value; }
    public T Get() => Value;
}
public class GenericReading<T>
{
    public T Value;
    public GenericReading(T value) { Value=value; }
    public virtual T Get() => Value;
}
public sealed class NodeReading : GenericReading<HeapNode>
{
    public int Extra;
    public NodeReading(HeapNode value,int extra) : base(value) { Extra=extra; }
    public override HeapNode Get() => new HeapNode(Value.Value+Extra,null);
}
public static class GenericState<T>
{
    public static int Value;
    static GenericState() { Value = 19; }
}
public static class LanguageRejected
{
    public static ref int ByRefExport(int a,int b) => ref StaticState.Starts;
    public static int ExceptionOverride(int a,int b) { Exception e=new OverriddenMessage(); return e.Message.Length+a+b; }
    private static int Expand<T>(int a) => a==0 ? 0 : Expand<Box<T>>(a-1);
    public static int GenericExpansion(int a,int b) => Expand<int>(a)+b;
}
public sealed class OverriddenMessage : Exception { public override string Message => "override"; }
public static class BadInitialization
{
    public static int Value;
    static BadInitialization() { try { throw new Exception("init"); } finally { Value=4; } }
}
