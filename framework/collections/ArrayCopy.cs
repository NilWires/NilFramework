using System;

namespace NilFramework.CompilerServices;

internal static class ArrayCopy<TSource, TTarget>
{
    private static bool RejectNull() => true; // closed-type metadata intrinsic

    private static TTarget Convert(TSource value)
    {
        object? boxed = value;
        if (boxed == null && RejectNull())
            throw new InvalidCastException();
        return (TTarget)boxed!;
    }

    public static void Copy(TSource[] source, int sourceIndex, TTarget[] target, int targetIndex, int count)
    {
        if (sourceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(sourceIndex));
        if (targetIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(targetIndex));
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (
            sourceIndex > source.Length
            || count > source.Length - sourceIndex
            || targetIndex > target.Length
            || count > target.Length - targetIndex
        )
            throw new ArgumentException("Source or destination array was not long enough.");
        if (object.ReferenceEquals(source, target) && targetIndex > sourceIndex)
        {
            for (int i = count - 1; i >= 0; i--)
                target[targetIndex + i] = Convert(source[sourceIndex + i]);
        }
        else
        {
            for (int i = 0; i < count; i++)
                target[targetIndex + i] = Convert(source[sourceIndex + i]);
        }
    }
}
