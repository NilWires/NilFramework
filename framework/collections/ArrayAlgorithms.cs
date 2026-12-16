using System;
using System.Collections.Generic;

namespace NilFramework.CompilerServices;

internal static class ArrayAlgorithms<T>
{
    public static void Sort(T[] array) => Sort(array, 0, array == null ? 0 : array.Length, null);

    public static void Sort(T[] array, int index, int length) => Sort(array, index, length, null);

    public static void Sort(T[] array, IComparer<T>? comparer) =>
        Sort(array, 0, array == null ? 0 : array.Length, comparer);

    public static void Sort(T[] array, Comparison<T> comparison)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if (comparison == null)
            throw new ArgumentNullException(nameof(comparison));
        Sort(array, 0, array.Length, Comparer<T>.Create(comparison));
    }

    public static void Sort(T[] array, int index, int length, IComparer<T>? comparer)
    {
        Check(array, index, length);
        if (length < 2)
            return;
        comparer ??= Comparer<T>.Default;
        try
        {
            // In-place heapsort: bounded stack and no scratch allocation.
            for (int root = length / 2 - 1; root >= 0; root--)
                Sift(array, index, root, length, comparer);
            for (int end = length - 1; end > 0; end--)
            {
                Swap(array, index, index + end);
                Sift(array, index, 0, end, comparer);
            }
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException("Unable to sort because the comparer returned inconsistent results.");
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("Failed to compare two elements in the array.", exception);
        }
    }

    private static void Swap(T[] array, int a, int b)
    {
        T value = array[a];
        array[a] = array[b];
        array[b] = value;
    }

    private static void Sift(T[] array, int offset, int root, int length, IComparer<T> comparer)
    {
        while (root < length / 2)
        {
            int child = root * 2 + 1;
            if (child + 1 < length && comparer.Compare(array[offset + child], array[offset + child + 1]) < 0)
                child++;
            if (comparer.Compare(array[offset + root], array[offset + child]) >= 0)
                return;
            Swap(array, offset + root, offset + child);
            root = child;
        }
    }

    public static int BinarySearch(T[] array, T value) =>
        BinarySearch(array, 0, array == null ? 0 : array.Length, value, null);

    public static int BinarySearch(T[] array, int index, int length, T value) =>
        BinarySearch(array, index, length, value, null);

    public static int BinarySearch(T[] array, T value, IComparer<T>? comparer) =>
        BinarySearch(array, 0, array == null ? 0 : array.Length, value, comparer);

    public static int BinarySearch(T[] array, int index, int length, T value, IComparer<T>? comparer)
    {
        Check(array, index, length);
        comparer ??= Comparer<T>.Default;
        int low = index,
            high = index + length - 1;
        try
        {
            while (low <= high)
            {
                int middle = low + ((high - low) >> 1);
                int order = comparer.Compare(array[middle], value);
                if (order == 0)
                    return middle;
                if (order < 0)
                    low = middle + 1;
                else
                    high = middle - 1;
            }
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("Failed to compare two elements in the array.", exception);
        }
        return ~low;
    }

    public static int FindIndex(T[] array, Predicate<T> match) =>
        FindIndex(array, 0, array == null ? 0 : array.Length, match);

    public static int FindIndex(T[] array, int startIndex, Predicate<T> match) =>
        FindIndex(array, startIndex, array == null ? 0 : array.Length - startIndex, match);

    public static int FindIndex(T[] array, int startIndex, int count, Predicate<T> match)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if ((uint)startIndex > (uint)array.Length)
            throw new ArgumentOutOfRangeException(nameof(startIndex));
        if (count < 0 || startIndex > array.Length - count)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (match == null)
            throw new ArgumentNullException(nameof(match));
        int end = startIndex + count;
        for (int i = startIndex; i < end; i++)
            if (match(array[i]))
                return i;
        return -1;
    }

    public static int FindLastIndex(T[] array, Predicate<T> match) =>
        FindLastIndex(array, array == null ? -1 : array.Length - 1, array == null ? 0 : array.Length, match);

    public static int FindLastIndex(T[] array, int startIndex, Predicate<T> match) =>
        FindLastIndex(array, startIndex, startIndex + 1, match);

    public static int FindLastIndex(T[] array, int startIndex, int count, Predicate<T> match)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if (match == null)
            throw new ArgumentNullException(nameof(match));
        if (array.Length == 0 ? startIndex != -1 : (uint)startIndex >= (uint)array.Length)
            throw new ArgumentOutOfRangeException(nameof(startIndex));
        if (count < 0 || startIndex - count + 1 < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        int end = startIndex - count;
        for (int i = startIndex; i > end; i--)
            if (match(array[i]))
                return i;
        return -1;
    }

    public static T? Find(T[] array, Predicate<T> match)
    {
        int index = FindIndex(array, match);
        return index < 0 ? default : array[index];
    }

    public static T? FindLast(T[] array, Predicate<T> match)
    {
        int index = FindLastIndex(array, match);
        return index < 0 ? default : array[index];
    }

    public static bool Exists(T[] array, Predicate<T> match) => FindIndex(array, match) >= 0;

    public static T[] FindAll(T[] array, Predicate<T> match)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if (match == null)
            throw new ArgumentNullException(nameof(match));
        var result = new List<T>();
        for (int i = 0; i < array.Length; i++)
            if (match(array[i]))
                result.Add(array[i]);
        return result.ToArray();
    }

    public static bool TrueForAll(T[] array, Predicate<T> match)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if (match == null)
            throw new ArgumentNullException(nameof(match));
        for (int i = 0; i < array.Length; i++)
            if (!match(array[i]))
                return false;
        return true;
    }

    public static void ForEach(T[] array, Action<T> action)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if (action == null)
            throw new ArgumentNullException(nameof(action));
        for (int i = 0; i < array.Length; i++)
            action(array[i]);
    }

    private static void Check(T[] array, int index, int length)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (index > array.Length - length)
            throw new ArgumentException("Invalid array range.");
    }
}
