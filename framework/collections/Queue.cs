using System;

namespace System.Collections.Generic;

public class Queue<T> : IReadOnlyCollection<T>
{
    private T[] items;
    private int head,
        count,
        version;

    public Queue()
        : this(0) { }

    public Queue(IEnumerable<T> collection)
        : this(0)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        foreach (T item in collection)
            Enqueue(item);
    }

    public Queue(T[] collection)
        : this(collection == null ? 0 : collection.Length)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        for (int i = 0; i < collection.Length; i++)
            Enqueue(collection[i]);
    }

    public Queue(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");
        items = new T[capacity];
    }

    public int Count => count;

    public bool Contains(T item)
    {
        var comparer = EqualityComparer<T>.Default;
        for (int i = 0; i < count; i++)
            if (comparer.Equals(items[Position(i)], item))
                return true;
        return false;
    }

    public int Capacity => items.Length;

    private int Position(int offset)
    {
        int untilEnd = items.Length - head;
        return offset < untilEnd ? head + offset : offset - untilEnd;
    }

    private void SetCapacity(int capacity)
    {
        var replacement = new T[capacity];
        for (int i = 0; i < count; i++)
            replacement[i] = items[Position(i)];
        items = replacement;
        head = 0;
        version = unchecked(version + 1);
    }

    public int EnsureCapacity(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");
        if (capacity > items.Length)
        {
            int minimumGrowth = items.Length > int.MaxValue - 4 ? int.MaxValue : items.Length + 4;
            int next = CollectionStorage<T>.Growth(items.Length, capacity);
            SetCapacity(next < minimumGrowth ? minimumGrowth : next);
        }
        return items.Length;
    }

    public void Enqueue(T item)
    {
        if (count == int.MaxValue)
            throw new OutOfMemoryException();
        EnsureCapacity(count + 1);
        items[Position(count)] = item;
        count++;
        version = unchecked(version + 1);
    }

    public T Dequeue()
    {
        if (count == 0)
            throw new InvalidOperationException("Queue is empty.");
        T result = items[head];
        items[head] = default!;
        head++;
        if (head == items.Length)
            head = 0;
        count--;
        version = unchecked(version + 1);
        return result;
    }

    public T Peek()
    {
        if (count == 0)
            throw new InvalidOperationException("Queue is empty.");
        return items[head];
    }

    public bool TryDequeue(out T result)
    {
        if (count == 0)
        {
            result = default!;
            return false;
        }
        result = Dequeue();
        return true;
    }

    public bool TryPeek(out T result)
    {
        if (count == 0)
        {
            result = default!;
            return false;
        }
        result = items[head];
        return true;
    }

    public void Clear()
    {
        for (int i = 0; i < count; i++)
            items[Position(i)] = default!;
        head = count = 0;
        version = unchecked(version + 1);
    }

    public void CopyTo(T[] array, int arrayIndex)
    {
        CollectionStorage<T>.CheckCopy(array, arrayIndex, count, true);
        for (int i = 0; i < count; i++)
            array[arrayIndex + i] = items[Position(i)];
    }

    public T[] ToArray()
    {
        var result = new T[count];
        CopyTo(result, 0);
        return result;
    }

    public void TrimExcess()
    {
        if (count < items.Length * 9L / 10)
            SetCapacity(count);
    }

    public Enumerator GetEnumerator() => new Enumerator(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly Queue<T> owner;
        private readonly int version;
        private int index;
        private T current;

        internal Enumerator(Queue<T> owner)
        {
            this.owner = owner;
            version = owner.version;
            index = -1;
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
            index = -1;
            current = default!;
        }

        public bool MoveNext()
        {
            if (version != owner.version)
                throw new InvalidOperationException("Collection was modified.");
            if (index == -2)
                return false;
            index++;
            if (index == owner.count)
            {
                index = -2;
                current = default!;
                return false;
            }
            current = owner.items[owner.Position(index)];
            return true;
        }

        public void Dispose()
        {
            index = -2;
            current = default!;
        }
    }
}
