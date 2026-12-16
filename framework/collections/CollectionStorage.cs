using System;

namespace System.Collections.Generic;

// Source profile, specialized by the AOT compiler. No runtime type lookup.
internal static class CollectionStorage<T>
{
    internal static int Growth(int capacity, int minimum)
    {
        int next =
            capacity == 0 ? 4
            : capacity > int.MaxValue / 2 ? int.MaxValue
            : capacity * 2;
        return next < minimum ? minimum : next;
    }

    internal static void CheckCopy(T[] array, int index, int count, bool strictIndex = false)
    {
        if (array == null)
            throw new ArgumentNullException("array");
        if (index < 0 || strictIndex && index > array.Length)
            throw new ArgumentOutOfRangeException("arrayIndex");
        if (index > array.Length || count > array.Length - index)
            throw new ArgumentException("Destination array is too small.");
    }
}
