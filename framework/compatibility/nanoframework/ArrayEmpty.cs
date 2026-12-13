namespace NilFramework.CompilerServices;
// One rooted empty array per closed T and managed context; no runtime primitive.
internal static class ArrayEmpty<T> {
    private static readonly T[] value=new T[0];
    public static T[] Empty()=>value;
}
