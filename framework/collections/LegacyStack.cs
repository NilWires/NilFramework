using System;
using System.Collections.Generic;

namespace System.Collections;

/// <summary>Non-generic last-in, first-out collection of nanoFramework and older .NET code.</summary>
public class Stack : ICollection, ICloneable
{
    private readonly Stack<object?> items;
    private object? syncRoot;

    public Stack()
    {
        items = new Stack<object?>();
    }

    public Stack(int capacity)
    {
        items = new Stack<object?>(capacity);
    }

    public Stack(ICollection collection)
        : this(collection == null ? 0 : collection.Count)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        foreach (object? item in collection)
            items.Push(item);
    }

    public virtual int Count => items.Count;
    public virtual bool IsSynchronized => false;
    public virtual object SyncRoot => syncRoot ?? (syncRoot = new object());

    public virtual void Push(object? value) => items.Push(value);

    public virtual object? Pop() => items.Pop();

    public virtual object? Peek() => items.Peek();

    public virtual void Clear() => items.Clear();

    public virtual bool Contains(object? value)
    {
        foreach (object? item in items)
            if (value == null ? item == null : value.Equals(item))
                return true;
        return false;
    }

    /// <summary>Copies the items, the one pushed last first.</summary>
    public virtual object?[] ToArray() => items.ToArray();

    public virtual void CopyTo(Array array, int index)
    {
        if (array == null)
            throw new ArgumentNullException("array");
        Array.Copy(items.ToArray(), 0, array, index, items.Count);
    }

    public virtual object Clone()
    {
        var copy = new Stack(items.Count);
        object?[] all = items.ToArray();
        for (int i = all.Length - 1; i >= 0; i--)
            copy.items.Push(all[i]);
        return copy;
    }

    public virtual IEnumerator GetEnumerator() => ((IEnumerable)items).GetEnumerator();
}
