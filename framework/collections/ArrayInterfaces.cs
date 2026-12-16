using System;
using System.Collections;
using System.Collections.Generic;

namespace NilFramework.CompilerServices;

// These helpers receive the original array. Interface conversion does not
// allocate a wrapper, change identity, or extend the target object ABI.
internal static class ArrayInterfaces<T>
{
    public static int get_Count(T[] array) => array.Length;

    public static bool get_IsReadOnly(T[] array) => true;

    private static void CheckIndex(T[] array, int index)
    {
        if ((uint)index >= (uint)array.Length)
            throw new ArgumentOutOfRangeException(nameof(index));
    }

    public static T get_Item(T[] array, int index)
    {
        CheckIndex(array, index);
        return array[index];
    }

    public static void set_Item(T[] array, int index, T value)
    {
        CheckIndex(array, index);
        array[index] = value;
    }

    public static int IndexOf(T[] array, T value)
    {
        for (int i = 0; i < array.Length; i++)
            if (EqualityComparer<T>.Default.Equals(array[i], value))
                return i;
        return -1;
    }

    public static bool Contains(T[] array, T value) => IndexOf(array, value) >= 0;

    public static void CopyTo(T[] array, T[] destination, int index)
    {
        Array.Copy(array, 0, destination, index, array.Length);
    }

    public static void Add(T[] array, T value) => throw new NotSupportedException("Collection was of a fixed size.");

    public static void Clear(T[] array) => throw new NotSupportedException("Collection is read-only.");

    public static bool Remove(T[] array, T value) => throw new NotSupportedException("Collection was of a fixed size.");

    public static void Insert(T[] array, int index, T value) =>
        throw new NotSupportedException("Collection was of a fixed size.");

    public static void RemoveAt(T[] array, int index) =>
        throw new NotSupportedException("Collection was of a fixed size.");

    public static IEnumerator<T> GetEnumerator(T[] array) => new Enumerator(array);

    public static IEnumerator GetUntypedEnumerator(T[] array) => new Enumerator(array);

    public static bool get_UntypedIsReadOnly(T[] array) => false;

    public static bool get_IsFixedSize(T[] array) => true;

    public static bool get_IsSynchronized(T[] array) => false;

    public static object get_SyncRoot(T[] array) => array;

    public static object? get_UntypedItem(T[] array, int index) => array[index];

    public static void set_UntypedItem(T[] array, int index, object? value) =>
        array[index] = value == null ? default! : (T)value;

    public static int UntypedIndexOf(T[] array, object? value)
    {
        if (value == null)
        {
            for (int i = 0; i < array.Length; i++)
                if ((object?)array[i] == null)
                    return i;
            return -1;
        }
        return value is T ? IndexOf(array, (T)value) : -1;
    }

    public static bool UntypedContains(T[] array, object? value) => UntypedIndexOf(array, value) >= 0;

    public static void UntypedCopyTo(T[] array, Array destination, int index) =>
        Array.Copy(array, 0, destination, index, array.Length);

    public static int UntypedAdd(T[] array, object? value) =>
        throw new NotSupportedException("Collection was of a fixed size.");

    public static void UntypedInsert(T[] array, int index, object? value) =>
        throw new NotSupportedException("Collection was of a fixed size.");

    public static void UntypedRemove(T[] array, object? value) =>
        throw new NotSupportedException("Collection was of a fixed size.");

    private sealed class Enumerator : IEnumerator<T>
    {
        private readonly T[] array;
        private int index = -1;

        public Enumerator(T[] array)
        {
            this.array = array;
        }

        public T Current =>
            index >= 0 && index < array.Length
                ? array[index]
                : throw new InvalidOperationException("Enumeration has not started or has finished.");
        object? IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (index < array.Length)
                index++;
            return index < array.Length;
        }

        public void Reset()
        {
            index = -1;
        }

        public void Dispose() { }
    }
}
