#if !NILFRAMEWORK_BINARY
extern alias nilbcl;
#endif
using System;using System.Collections.Generic;

namespace System.Collections;

/// <summary>Non-generic storage for nanoFramework's generated typed lists.</summary>
#if NILFRAMEWORK_BINARY
public class ArrayList : IList, ICloneable
#else
public class ArrayList : IList, ICloneable, nilbcl::System.Collections.IEnumerable
#endif
{
    private readonly List<object?> items;
    private object? syncRoot;

    public ArrayList()
        : this(0) { }

    public ArrayList(int capacity)
    {
        items = new List<object?>(capacity);
    }

    public ArrayList(IEnumerable collection)
        : this()
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        foreach (object? item in collection)
            Add(item);
    }

    public ArrayList(object?[] collection)
        : this(collection == null ? 0 : collection.Length)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        for (int i = 0; i < collection.Length; i++)
            Add(collection[i]);
    }

    public virtual int Count => items.Count;
    public virtual int Capacity
    {
        get => items.Capacity;
        set => items.Capacity = value;
    }
    public virtual bool IsReadOnly => false;
    public virtual bool IsFixedSize => false;
    public virtual bool IsSynchronized => false;
    public virtual object SyncRoot => syncRoot ?? (syncRoot = new object());
    public virtual object? this[int index]
    {
        get => items[index];
        set => items[index] = value;
    }

    public virtual int Add(object? value)
    {
        int index = items.Count;
        items.Add(value);
        return index;
    }

    public void AddRange(IEnumerable collection)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        if (collection == this)
        {
            items.AddRange(items.ToArray());
            return;
        }
        foreach (object? item in collection)
            items.Add(item);
    }

    public virtual bool Contains(object? value) => items.Contains(value);

    public virtual int IndexOf(object? value) => items.IndexOf(value);

    public virtual int IndexOf(object? value, int startIndex) => items.IndexOf(value, startIndex);

    public virtual int IndexOf(object? value, int startIndex, int count) => items.IndexOf(value, startIndex, count);

    public int LastIndexOf(object? value) => LastIndexOf(value, items.Count - 1, items.Count);

    public int LastIndexOf(object? value, int startIndex)
    {
        if (startIndex >= items.Count)
            throw new ArgumentOutOfRangeException(nameof(startIndex));
        return LastIndexOf(value, startIndex, startIndex + 1);
    }

    public int LastIndexOf(object? value, int startIndex, int count)
    {
        if (items.Count == 0)
            return -1;
        if (startIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(startIndex));
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (startIndex >= items.Count)
            throw new ArgumentOutOfRangeException(nameof(startIndex));
        if (count > startIndex + 1)
            throw new ArgumentOutOfRangeException(nameof(count));
        return items.LastIndexOf(value, startIndex, count);
    }

    public virtual void Insert(int index, object? value) => items.Insert(index, value);

    public virtual void Remove(object? value)
    {
        items.Remove(value);
    }

    public virtual void RemoveAt(int index) => items.RemoveAt(index);

    public void RemoveRange(int index, int count) => items.RemoveRange(index, count);

    public virtual void Clear() => items.Clear();

    public virtual object Clone()
    {
        // Copy storage and enumeration state, but retain element identities.
        int size = items.Count;
        var copy = new ArrayList(size);
        for (int i = 0; i < size; i++)
            copy.Add(items[i]);
        return copy;
    }

    public void Reverse() => items.Reverse();

    public void Reverse(int index, int count) => items.Reverse(index, count);

    private sealed class CompareAdapter : IComparer<object?>
    {
        private readonly IComparer comparer;

        public CompareAdapter(IComparer comparer)
        {
            this.comparer = comparer;
        }

        public int Compare(object? x, object? y) => comparer.Compare(x, y);
    }

    public void Sort() => Sort(0, items.Count, null);

    public void Sort(IComparer? comparer) => Sort(0, items.Count, comparer);

    public void Sort(int index, int count, IComparer? comparer) =>
        items.Sort(index, count, new CompareAdapter(comparer ?? Comparer.Default));

    public int BinarySearch(object? value) => BinarySearch(0, items.Count, value, null);

    public virtual int BinarySearch(object? value, IComparer? comparer) =>
        BinarySearch(0, items.Count, value, comparer);

    public int BinarySearch(int index, int count, object? value, IComparer? comparer) =>
        items.BinarySearch(index, count, value, new CompareAdapter(comparer ?? Comparer.Default));

    public void TrimToSize()
    {
        items.Capacity = items.Count;
    }

    public virtual object?[] ToArray() => items.ToArray();

    // AOT uses this only for an adjacent typeof(T) argument and a safe base
    // dispatch. The general dynamic-Type/override path remains ToArray(Type).
    internal Array ToArrayKnown<T>(Type type)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));
        var result = new T[items.Count];
        NilFramework.CompilerServices.ArrayCopy<object?, T>.Copy(items.ToArray(), 0, result, 0, items.Count);
        return result;
    }

    public virtual Array ToArray(Type type)
    {
        var array = NilFramework.CompilerServices.TypeMetadata.CreateArray(type, items.Count);
        Array.Copy(items.ToArray(), 0, array, 0, items.Count);
        return array;
    }

    public void CopyTo(object?[] array) => items.CopyTo(array);

    public virtual void CopyTo(Array array) => CopyTo(array, 0);

    public void CopyTo(object?[] array, int arrayIndex) => items.CopyTo(array, arrayIndex);

    public void CopyTo(int index, object?[] array, int arrayIndex, int count) =>
        items.CopyTo(index, array, arrayIndex, count);

    public virtual void CopyTo(Array array, int index) => Array.Copy(items.ToArray(), 0, array, index, items.Count);

    public void CopyTo(int index, Array array, int arrayIndex, int count)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (index > items.Count - count)
            throw new ArgumentException("Invalid source range.");
        var snapshot = new object?[count];
        items.CopyTo(index, snapshot, 0, count);
        Array.Copy(snapshot, 0, array, arrayIndex, count);
    }

    public virtual IEnumerator GetEnumerator() => ((IEnumerable)items).GetEnumerator();
    // See the note on the reference interface at the top of List.cs.
#if !NILFRAMEWORK_BINARY
    nilbcl::System.Collections.IEnumerator nilbcl::System.Collections.IEnumerable.GetEnumerator() =>
        (nilbcl::System.Collections.IEnumerator)(object)GetEnumerator();
#endif
}
