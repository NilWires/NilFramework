using System;

namespace System.Collections.Generic;

public class Stack<T> : IReadOnlyCollection<T>
{
    private T[] items;
    private int count,
        version;

    public Stack()
        : this(0) { }

    public Stack(IEnumerable<T> collection)
        : this(0)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        foreach (T item in collection)
            Push(item);
    }

    public Stack(T[] collection)
        : this(collection == null ? 0 : collection.Length)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        for (int i = 0; i < collection.Length; i++)
            Push(collection[i]);
    }

    public Stack(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");
        items = new T[capacity];
    }

    public int Count => count;

    public bool Contains(T item)
    {
        var comparer = EqualityComparer<T>.Default;
        for (int i = count - 1; i >= 0; i--)
            if (comparer.Equals(items[i], item))
                return true;
        return false;
    }

    public int Capacity => items.Length;

    public int EnsureCapacity(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");
        if (capacity > items.Length)
        {
            var replacement = new T[CollectionStorage<T>.Growth(items.Length, capacity)];
            for (int i = 0; i < count; i++)
                replacement[i] = items[i];
            items = replacement;
        }
        return items.Length;
    }

    public void Push(T item)
    {
        if (count == int.MaxValue)
            throw new OutOfMemoryException();
        EnsureCapacity(count + 1);
        items[count++] = item;
        version = unchecked(version + 1);
    }

    public T Pop()
    {
        if (count == 0)
            throw new InvalidOperationException("Stack is empty.");
        T result = items[--count];
        items[count] = default!;
        version = unchecked(version + 1);
        return result;
    }

    public T Peek()
    {
        if (count == 0)
            throw new InvalidOperationException("Stack is empty.");
        return items[count - 1];
    }

    public bool TryPop(out T result)
    {
        if (count == 0)
        {
            result = default!;
            return false;
        }
        result = Pop();
        return true;
    }

    public bool TryPeek(out T result)
    {
        if (count == 0)
        {
            result = default!;
            return false;
        }
        result = Peek();
        return true;
    }

    public void Clear()
    {
        for (int i = 0; i < count; i++)
            items[i] = default!;
        count = 0;
        version = unchecked(version + 1);
    }

    public void CopyTo(T[] array, int arrayIndex)
    {
        CollectionStorage<T>.CheckCopy(array, arrayIndex, count, true);
        for (int i = 0; i < count; i++)
            array[arrayIndex + i] = items[count - i - 1];
    }

    public T[] ToArray()
    {
        var result = new T[count];
        CopyTo(result, 0);
        return result;
    }

    public void TrimExcess()
    {
        if (count >= items.Length * 9L / 10)
            return;
        var replacement = new T[count];
        for (int i = 0; i < count; i++)
            replacement[i] = items[i];
        items = replacement;
    }

    public Enumerator GetEnumerator() => new Enumerator(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly Stack<T> owner;
        private readonly int version;
        private int index;
        private T current;

        internal Enumerator(Stack<T> owner)
        {
            this.owner = owner;
            version = owner.version;
            index = -2;
            current = default!;
        }

        public T Current => current;
        object? Collections.IEnumerator.Current
        {
            get
            {
                if (index < 0)
                    throw new InvalidOperationException();
                return current;
            }
        }

        void Collections.IEnumerator.Reset()
        {
            if (version != owner.version)
                throw new InvalidOperationException("Collection was modified.");
            index = -2;
            current = default!;
        }

        public bool MoveNext()
        {
            if (version != owner.version)
                throw new InvalidOperationException("Collection was modified.");
            if (index == -1)
                return false;
            index = index == -2 ? owner.count - 1 : index - 1;
            if (index < 0)
            {
                current = default!;
                return false;
            }
            current = owner.items[index];
            return true;
        }

        public void Dispose()
        {
            index = -1;
        }
    }
}
