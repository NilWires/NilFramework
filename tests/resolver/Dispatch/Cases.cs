namespace NilFramework.Tests.Resolver;

public interface IValue<T> { T Read(); }
public class Parent<T>
{
    public T Field = default!;
    public static T Storage = default!;
    public U Inherited<U>(U value) => value;
    public virtual U Transform<U>(T first, U second) => default!;
}
public sealed class Child<T> : Parent<T>, IValue<T>
{
    public override U Transform<U>(T first, U second) => second;
    T IValue<T>.Read() => Field;
}
public class Slot { public virtual int Read() => 10; }
public class NewSlot : Slot { public new virtual int Read() => 20; }
public sealed class LastSlot : NewSlot { public override int Read() => 30; }
public sealed class Multi : IValue<int>, IValue<long>
{
    int IValue<int>.Read() => 31;
    long IValue<long>.Read() => 9000000001L;
}
public struct Counter : IValue<int>, System.IDisposable
{
    public int Value;
    int IValue<int>.Read() => ++Value;
    void System.IDisposable.Dispose() { Value += 10; }
    public override bool Equals(object? other) => other is Counter value && value.Value == Value;
    public override int GetHashCode() => Value + 17;
}
public static class DispatchCases
{
    private static int Constrained<T>(ref T value) where T : struct, IValue<int> => value.Read();
    private static void Dispose<T>(ref T value) where T : struct, System.IDisposable => value.Dispose();
    public static int Run()
    {
        int bits = 0;
        var child = new Child<long>(); child.Field = 9000000000L;
        if (child.Field == 9000000000L && child.Inherited<int>(19) == 19) bits |= 1;
        Child<long>.Storage = 73; Child<int>.Storage = 41;
        if (Parent<long>.Storage == 73 && Parent<int>.Storage == 41) bits |= 2;
        Parent<long> parent = child;
        if (parent.Transform<string>(1L, "virtual") == "virtual") bits |= 4;
        IValue<long> view = child; if (view.Read() == 9000000000L) bits |= 8;
        var last = new LastSlot(); Slot first = last; NewSlot second = last;
        if (first.Read() == 10 && second.Read() == 30 && last.Read() == 30) bits |= 16;
        var multi = new Multi(); IValue<int> left = multi; IValue<long> right = multi;
        if (left.Read() == 31 && right.Read() == 9000000001L) bits |= 32;
        var counter = new Counter { Value = 5 };
        if (Constrained<Counter>(ref counter) == 6) { Dispose<Counter>(ref counter); if (counter.Value == 16) bits |= 64; }
        object boxed = counter;
        if (boxed.Equals(new Counter { Value = 16 }) && boxed.GetHashCode() == 33) bits |= 128;
        return bits;
    }
}
