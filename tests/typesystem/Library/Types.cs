namespace NilFramework.Tests.TypeSystem;

public interface ICell<T> { T Read(); void Write(T value); }
public class Base<T>
{
    public T Value = default!;
    public T Echo(T value) => value;
    public virtual int Kind() => 1;
    public U Choose<U>(T first, U second) => second;
    public T Transform(T value) => value;
    public long Transform(long value) => value + 1;
    public int Array(T[] value) => 1;
    public int Array(long[] value) => 2;
    public U Map<U>(T first, U second) => default!;
    public U Map<U>(long first, U second) => second;
}
public sealed class Cell<T> : Base<T>, ICell<T>
{
    T ICell<T>.Read() => Value;
    void ICell<T>.Write(T value) { Value = value; }
    public override int Kind() => 2;
}
public class Outer<T>
{
    public class Inner<U>
    {
        public T First = default!;
        public U Second = default!;
        public V Pick<V>(V value) => value;
    }
}
public struct Pair<T, U> { public T First; public U Second; }
public static class GenericCaller<T>
{
    public static Pair<T, U> Make<U>(T first, U second) => new Pair<T, U> { First = first, Second = second };
}
public static class Functions
{
    public static T Transform<T>(Base<T> owner, T value) => owner.Transform(value);
    public static int Array<T>(Base<T> owner, T[] value) => owner.Array(value);
    public static U Map<T, U>(Base<T> owner, T first, U second) => owner.Map<U>(first, second);
    public static T Identity<T>(T value) => value;
    public static T Read<T>(ref T value) => value;
    public static T New<T>() where T : new() => new T();
    public static T Reference<T>(T value) where T : class => value;
    public static T Value<T>(T value) where T : struct => value;
    public static T Device<T>(T value) where T : ICell<int> => value;
}
