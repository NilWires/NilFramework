namespace NilFramework.CompilerServices;

internal static class NullableComparison<T>
    where T : struct
{
    public static int Compare(T left, T right)
    {
        object boxed = left;
        if (boxed is System.IComparable<T> generic)
            return generic.CompareTo(right);
        if (boxed is System.IComparable comparable)
            return comparable.CompareTo(right);
        throw new System.ArgumentException("At least one object must implement IComparable.");
    }
}
