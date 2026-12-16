using System;
using System.Collections.Generic;

namespace System.Collections;

/// <summary>Non-generic first-in, first-out collection of nanoFramework and older .NET code.</summary>
public class Queue : ICollection, ICloneable
{
    private readonly Queue<object?> items;
    private object? syncRoot;

    public Queue()
    {
        items = new Queue<object?>();
    }

    public Queue(int capacity)
    {
        items = new Queue<object?>(capacity);
    }

    public Queue(ICollection collection)
        : this(collection == null ? 0 : collection.Count)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        foreach (object? item in collection)
            items.Enqueue(item);
    }

    public virtual int Count => items.Count;
    public virtual bool IsSynchronized => false;
    public virtual object SyncRoot => syncRoot ?? (syncRoot = new object());

    public virtual void Enqueue(object? value) => items.Enqueue(value);

    public virtual object? Dequeue() => items.Dequeue();

    public virtual object? Peek() => items.Peek();

    public virtual void Clear() => items.Clear();

    public virtual bool Contains(object? value)
    {
        foreach (object? item in items)
            if (value == null ? item == null : value.Equals(item))
                return true;
        return false;
    }

    public virtual object?[] ToArray() => items.ToArray();

    public virtual void CopyTo(Array array, int index)
    {
        if (array == null)
            throw new ArgumentNullException("array");
        Array.Copy(items.ToArray(), 0, array, index, items.Count);
    }

    public virtual object Clone()
    {
        var copy = new Queue(items.Count);
        foreach (object? item in items)
            copy.items.Enqueue(item);
        return copy;
    }

    public virtual IEnumerator GetEnumerator() => ((IEnumerable)items).GetEnumerator();
}
