using System;

namespace NilFramework.CompilerServices;

internal static class ArrayAssignment<TSource, TTarget>
{
    // Replaced only for the compiler's closed, validated widening pairs.
    private static TTarget Convert(TSource value) => (TTarget)(object)value!;

    public static void Set(TTarget[] array, int index, object value) => array[index] = Convert((TSource)value);
}
