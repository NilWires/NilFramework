#if !NILFRAMEWORK_BINARY
extern alias nilbcl;
#endif
// The C# compiler accepts a collection initializer only for a type that implements the IEnumerable of the
// reference library it compiles against, and the collections here implement the IEnumerable of these sources.
// So the collections that have Add also name the reference interface (through the alias nilbcl that
// NilFramework.Collections.props gives System.Runtime). The compiler of the firmware knows both interfaces by
// one name, so the extra method returns the same enumerator as the method of the interface of these sources.
using System;

namespace System.Collections.Generic;

/// <summary>Embedded source profile: indexed storage and generic collection interfaces.</summary>
#if NILFRAMEWORK_BINARY
public class List<T> : IReadOnlyList<T>, IList<T>
#else
public class List<T> : IReadOnlyList<T>, IList<T>, nilbcl::System.Collections.IEnumerable
#endif
{
    private T[] items;
    private int count,
        version;

    public List()
        : this(0) { }

    public List(IEnumerable<T> collection)
        : this(0)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        foreach (T item in collection)
            Add(item);
    }

    public List(T[] collection)
        : this(collection == null ? 0 : collection.Length)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        for (int i = 0; i < collection.Length; i++)
            items[i] = collection[i];
        count = collection.Length;
    }

    public List(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");
        items = new T[capacity];
    }

    public int Count => count;
    public bool IsReadOnly => false;

    public bool Contains(T item) => IndexOf(item) >= 0;

    public int IndexOf(T item) => IndexOf(item, 0, count);

    public int IndexOf(T item, int index) => IndexOf(item, index, count - index);

    public int IndexOf(T item, int index, int count)
    {
        if ((uint)index > (uint)this.count)
            throw new ArgumentOutOfRangeException("index");
        if (count < 0 || count > this.count - index)
            throw new ArgumentOutOfRangeException("count");
        var comparer = EqualityComparer<T>.Default;
        for (int i = index; i < index + count; i++)
            if (comparer.Equals(items[i], item))
                return i;
        return -1;
    }

    public int LastIndexOf(T item) => LastIndexOf(item, count - 1, count);

    public int LastIndexOf(T item, int index)
    {
        if (index >= count)
            throw new ArgumentOutOfRangeException(nameof(index));
        return LastIndexOf(item, index, index + 1);
    }

    public int LastIndexOf(T item, int index, int count)
    {
        // CLR returns -1 for an empty list before checking this overload's range.
        if (this.count == 0)
            return -1;
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (index >= this.count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (count > index + 1)
            throw new ArgumentOutOfRangeException(nameof(count));
        var comparer = EqualityComparer<T>.Default;
        int end = index - count;
        for (int i = index; i > end; i--)
            if (comparer.Equals(items[i], item))
                return i;
        return -1;
    }

    public bool Remove(T item)
    {
        int index = IndexOf(item);
        if (index < 0)
            return false;
        RemoveAt(index);
        return true;
    }

    public int Capacity
    {
        get => items.Length;
        set
        {
            if (value < count)
                throw new ArgumentOutOfRangeException("value");
            if (value == items.Length)
                return;
            var replacement = new T[value];
            for (int i = 0; i < count; i++)
                replacement[i] = items[i];
            items = replacement;
        }
    }

    public T this[int index]
    {
        get
        {
            CheckIndex(index);
            return items[index];
        }
        set
        {
            CheckIndex(index);
            items[index] = value;
            version = unchecked(version + 1);
        }
    }

    private void CheckIndex(int index)
    {
        if ((uint)index >= (uint)count)
            throw new ArgumentOutOfRangeException("index");
    }

    public int EnsureCapacity(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");
        if (items.Length < capacity)
            Capacity = CollectionStorage<T>.Growth(items.Length, capacity);
        return items.Length;
    }

    public void Add(T item)
    {
        if (count == int.MaxValue)
            throw new OutOfMemoryException();
        EnsureCapacity(count + 1);
        items[count++] = item;
        version = unchecked(version + 1);
    }

    public void Insert(int index, T item)
    {
        if ((uint)index > (uint)count)
            throw new ArgumentOutOfRangeException("index");
        if (count == int.MaxValue)
            throw new OutOfMemoryException();
        EnsureCapacity(count + 1);
        for (int i = count; i > index; i--)
            items[i] = items[i - 1];
        items[index] = item;
        count++;
        version = unchecked(version + 1);
    }

    public void AddRange(T[] collection) => InsertRange(count, collection);

    public void InsertRange(int index, T[] collection)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        if ((uint)index > (uint)count)
            throw new ArgumentOutOfRangeException("index");
        int added = collection.Length;
        if (added == 0)
            return;
        if (added > int.MaxValue - count)
            throw new OutOfMemoryException();
        EnsureCapacity(count + added);
        for (int i = count - 1; i >= index; i--)
            items[i + added] = items[i];
        for (int i = 0; i < added; i++)
            items[index + i] = collection[i];
        count += added;
        version = unchecked(version + 1);
    }

    public void AddRange(IEnumerable<T> collection)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        // Preserve self-add semantics without enumerating a collection we mutate.
        if (collection == this)
        {
            AddRange(ToArray());
            return;
        }
        foreach (T item in collection)
            Add(item);
    }

    public void InsertRange(int index, IEnumerable<T> collection)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        if ((uint)index > (uint)count)
            throw new ArgumentOutOfRangeException("index");
        if (collection == this)
        {
            InsertRange(index, ToArray());
            return;
        }
        foreach (T item in collection)
            Insert(index++, item);
    }

    public List<T> GetRange(int index, int count)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException("index");
        if (count < 0)
            throw new ArgumentOutOfRangeException("count");
        if (index > this.count - count)
            throw new ArgumentException("Invalid source range.");
        var result = new List<T>(count);
        for (int i = 0; i < count; i++)
            result.Add(items[index + i]);
        return result;
    }

    public void Reverse() => Reverse(0, count);

    public void Sort() => Sort(0, count, null);

    public void Sort(IComparer<T>? comparer) => Sort(0, count, comparer);

    public void Sort(Comparison<T> comparison) => Sort(0, count, Comparer<T>.Create(comparison));

    public bool Exists(Predicate<T> match) => FindIndex(match) >= 0;

    public int FindIndex(Predicate<T> match) => FindIndex(0, count, match);

    public int FindIndex(int startIndex, Predicate<T> match) => FindIndex(startIndex, count - startIndex, match);

    public int FindIndex(int startIndex, int count, Predicate<T> match)
    {
        if ((uint)startIndex > (uint)this.count)
            throw new ArgumentOutOfRangeException(nameof(startIndex));
        if (count < 0 || startIndex > this.count - count)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (match == null)
            throw new ArgumentNullException(nameof(match));
        int end = startIndex + count;
        for (int i = startIndex; i < end; i++)
            if (match(items[i]))
                return i;
        return -1;
    }

    public int FindLastIndex(Predicate<T> match) => FindLastIndex(count - 1, count, match);

    public int FindLastIndex(int startIndex, Predicate<T> match) => FindLastIndex(startIndex, startIndex + 1, match);

    public int FindLastIndex(int startIndex, int count, Predicate<T> match)
    {
        if (match == null)
            throw new ArgumentNullException(nameof(match));
        if (this.count == 0 ? startIndex != -1 : (uint)startIndex >= (uint)this.count)
            throw new ArgumentOutOfRangeException(nameof(startIndex));
        if (count < 0 || startIndex - count + 1 < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        int end = startIndex - count;
        for (int i = startIndex; i > end; i--)
            if (match(items[i]))
                return i;
        return -1;
    }

    public T? FindLast(Predicate<T> match)
    {
        int index = FindLastIndex(match);
        return index < 0 ? default : items[index];
    }

    public int RemoveAll(Predicate<T> match)
    {
        if (match == null)
            throw new ArgumentNullException(nameof(match));
        int free = 0;
        while (free < count && !match(items[free]))
            free++;
        if (free == count)
            return 0;
        int current = free + 1;
        while (current < count)
        {
            while (current < count && match(items[current]))
                current++;
            if (current < count)
                items[free++] = items[current++];
        }
        int removed = count - free;
        for (int i = free; i < count; i++)
            items[i] = default!;
        count = free;
        version = unchecked(version + 1);
        return removed;
    }

    public T? Find(Predicate<T> match)
    {
        int index = FindIndex(match);
        return index < 0 ? default : items[index];
    }

    public List<T> FindAll(Predicate<T> match)
    {
        if (match == null)
            throw new ArgumentNullException(nameof(match));
        var result = new List<T>();
        for (int i = 0; i < count; i++)
            if (match(items[i]))
                result.Add(items[i]);
        return result;
    }

    public bool TrueForAll(Predicate<T> match)
    {
        if (match == null)
            throw new ArgumentNullException(nameof(match));
        for (int i = 0; i < count; i++)
            if (!match(items[i]))
                return false;
        return true;
    }

    public List<TOutput> ConvertAll<TOutput>(Converter<T, TOutput> converter)
    {
        if (converter == null)
            throw new ArgumentNullException(nameof(converter));
        var result = new List<TOutput>(count);
        for (int i = 0; i < count; i++)
            result.Add(converter(items[i]));
        return result;
    }

    public void ForEach(Action<T> action)
    {
        if (action == null)
            throw new ArgumentNullException(nameof(action));
        int originalVersion = version;
        for (int i = 0; i < count && originalVersion == version; i++)
            action(items[i]);
        if (originalVersion != version)
            throw new InvalidOperationException("Collection was modified.");
    }

    public void Sort(int index, int count, IComparer<T>? comparer)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (index > this.count - count)
            throw new ArgumentException("Invalid list range.");
        NilFramework.CompilerServices.ArrayAlgorithms<T>.Sort(items, index, count, comparer);
        version = unchecked(version + 1);
    }

    public int BinarySearch(T item) => BinarySearch(0, count, item, null);

    public int BinarySearch(T item, IComparer<T>? comparer) => BinarySearch(0, count, item, comparer);

    public int BinarySearch(int index, int count, T item, IComparer<T>? comparer)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (index > this.count - count)
            throw new ArgumentException("Invalid list range.");
        return NilFramework.CompilerServices.ArrayAlgorithms<T>.BinarySearch(items, index, count, item, comparer);
    }

    public void Reverse(int index, int count)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException("index");
        if (count < 0)
            throw new ArgumentOutOfRangeException("count");
        if (index > this.count - count)
            throw new ArgumentException("Invalid source range.");
        for (int left = index, right = index + count - 1; left < right; left++, right--)
        {
            T item = items[left];
            items[left] = items[right];
            items[right] = item;
        }
        version = unchecked(version + 1);
    }

    public void RemoveAt(int index)
    {
        CheckIndex(index);
        count--;
        for (int i = index; i < count; i++)
            items[i] = items[i + 1];
        items[count] = default!;
        version = unchecked(version + 1);
    }

    public void RemoveRange(int index, int count)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException("index");
        if (count < 0)
            throw new ArgumentOutOfRangeException("count");
        if (index > this.count || count > this.count - index)
            throw new ArgumentException("Invalid range.");
        if (count == 0)
            return;
        int remaining = this.count - count;
        for (int i = index; i < remaining; i++)
            items[i] = items[i + count];
        for (int i = remaining; i < this.count; i++)
            items[i] = default!;
        this.count = remaining;
        version = unchecked(version + 1);
    }

    public void Clear()
    {
        for (int i = 0; i < count; i++)
            items[i] = default!;
        count = 0;
        version = unchecked(version + 1);
    }

    public void CopyTo(T[] array) => CopyTo(array, 0);

    public void CopyTo(T[] array, int arrayIndex) => CopyTo(0, array, arrayIndex, count);

    public void CopyTo(int index, T[] array, int arrayIndex, int count)
    {
        // Match the typed List.CopyTo argument checks before touching either array.
        if (this.count - index < count)
            throw new ArgumentException("Invalid source range.");
        if (index < 0)
            throw new ArgumentOutOfRangeException("index");
        if (count < 0)
            throw new ArgumentOutOfRangeException("count");
        CollectionStorage<T>.CheckCopy(array, arrayIndex, count);
        for (int i = 0; i < count; i++)
            array[arrayIndex + i] = items[index + i];
    }

    public T[] ToArray()
    {
        var result = new T[count];
        for (int i = 0; i < count; i++)
            result[i] = items[i];
        return result;
    }

    public void TrimExcess()
    {
        if (count < items.Length * 9L / 10)
            Capacity = count;
    }

    public Enumerator GetEnumerator() => new Enumerator(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();

#if !NILFRAMEWORK_BINARY
    nilbcl::System.Collections.IEnumerator nilbcl::System.Collections.IEnumerable.GetEnumerator() =>
        (nilbcl::System.Collections.IEnumerator)(object)GetEnumerator();
#endif

    public struct Enumerator : IEnumerator<T>
    {
        private readonly List<T> owner;
        private readonly int version;
        private int index;
        private T current;

        internal Enumerator(List<T> owner)
        {
            this.owner = owner;
            version = owner.version;
            index = 0;
            current = default!;
        }

        public T Current => current;
        object? Collections.IEnumerator.Current
        {
            get
            {
                if (index == 0 || index == owner.count + 1)
                    throw new InvalidOperationException();
                return current;
            }
        }

        void Collections.IEnumerator.Reset()
        {
            if (version != owner.version)
                throw new InvalidOperationException("Collection was modified.");
            index = 0;
            current = default!;
        }

        public bool MoveNext()
        {
            if (version != owner.version)
                throw new InvalidOperationException("Collection was modified.");
            if (index < owner.count)
            {
                current = owner.items[index++];
                return true;
            }
            index = owner.count + 1;
            current = default!;
            return false;
        }

        public void Dispose() { }
    }
}
