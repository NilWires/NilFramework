using System;
using System.Collections.Generic;

namespace NilFramework.CompilerServices;

internal static class ArrayPairAlgorithms<TKey, TValue>
{
    public static void Sort(TKey[] keys, TValue[]? items) => Sort(keys, items, 0, keys == null ? 0 : keys.Length, null);

    public static void Sort(TKey[] keys, TValue[]? items, IComparer<TKey>? comparer) =>
        Sort(keys, items, 0, keys == null ? 0 : keys.Length, comparer);

    public static void Sort(TKey[] keys, TValue[]? items, int index, int length) =>
        Sort(keys, items, index, length, null);

    public static void Sort(TKey[] keys, TValue[]? items, int index, int length, IComparer<TKey>? comparer)
    {
        if (keys == null)
            throw new ArgumentNullException(nameof(keys));
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (index > keys.Length - length || items != null && index > items.Length - length)
            throw new ArgumentException("Invalid array range.");
        if (length < 2)
            return;
        comparer ??= Comparer<TKey>.Default;
        try
        {
            for (int root = length / 2 - 1; root >= 0; root--)
                Sift(keys, items, index, root, length, comparer);
            for (int end = length - 1; end > 0; end--)
            {
                Swap(keys, items, index, index + end);
                Sift(keys, items, index, 0, end, comparer);
            }
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException("Unable to sort because the comparer returned inconsistent results.");
        }
        catch (Exception error)
        {
            throw new InvalidOperationException("Failed to compare two elements in the array.", error);
        }
    }

    private static void Swap(TKey[] keys, TValue[]? items, int a, int b)
    {
        TKey key = keys[a];
        keys[a] = keys[b];
        keys[b] = key;
        if (items != null)
        {
            TValue value = items[a];
            items[a] = items[b];
            items[b] = value;
        }
    }

    private static void Sift(TKey[] keys, TValue[]? items, int offset, int root, int length, IComparer<TKey> comparer)
    {
        while (root < length / 2)
        {
            int child = root * 2 + 1;
            if (child + 1 < length && comparer.Compare(keys[offset + child], keys[offset + child + 1]) < 0)
                child++;
            if (comparer.Compare(keys[offset + root], keys[offset + child]) >= 0)
                return;
            Swap(keys, items, offset + root, offset + child);
            root = child;
        }
    }
}

internal static class ArrayMapping<TInput, TOutput>
{
    public static TOutput[] ConvertAll(TInput[] array, Converter<TInput, TOutput> converter)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if (converter == null)
            throw new ArgumentNullException(nameof(converter));
        var result = new TOutput[array.Length];
        for (int i = 0; i < array.Length; i++)
            result[i] = converter(array[i]);
        return result;
    }
}
