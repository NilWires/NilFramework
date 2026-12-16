#if !NILFRAMEWORK_BINARY
extern alias nilbcl;
#endif
using System;

namespace System.Collections.Generic;

#if NILFRAMEWORK_BINARY
public class HashSet<T> : ISet<T>, IReadOnlyCollection<T>
#else
public class HashSet<T> : ISet<T>, IReadOnlyCollection<T>, nilbcl::System.Collections.IEnumerable
#endif
{
    private readonly Dictionary<T, byte> items;
    private int version;

    public HashSet()
        : this(0, null) { }

    public HashSet(int capacity)
        : this(capacity, null) { }

    public HashSet(IEqualityComparer<T>? comparer)
        : this(0, comparer) { }

    public HashSet(int capacity, IEqualityComparer<T>? comparer)
    {
        items = new Dictionary<T, byte>(capacity, comparer, true);
    }

    public HashSet(IEnumerable<T> collection)
        : this(collection, null) { }

    public HashSet(IEnumerable<T> collection, IEqualityComparer<T>? comparer)
        : this(0, comparer)
    {
        UnionWith(collection);
    }

    public HashSet(T[] collection)
        : this(0, null)
    {
        UnionWith(collection);
    }

    public int Count => items.Count;
    public IEqualityComparer<T> Comparer => items.Comparer;
    public bool IsReadOnly => false;

    public bool Add(T item)
    {
        if (!items.TryAdd(item, 0))
            return false;
        version = unchecked(version + 1);
        return true;
    }

    void ICollection<T>.Add(T item)
    {
        Add(item);
    }

    public bool Contains(T item) => items.ContainsKey(item);

    public bool TryGetValue(T equalValue, out T actualValue) => items.TryGetStoredKey(equalValue, out actualValue);

    public bool Remove(T item) => items.Remove(item);

    public void Clear()
    {
        items.Clear();
    }

    public int EnsureCapacity(int capacity) => items.EnsureCapacity(capacity);

    public void CopyTo(T[] array) => CopyTo(array, 0, Count);

    public void CopyTo(T[] array, int arrayIndex) => CopyTo(array, arrayIndex, Count);

    public void CopyTo(T[] array, int arrayIndex, int count)
    {
        if (count < 0 || count > Count)
            throw new ArgumentOutOfRangeException("count");
        CollectionStorage<T>.CheckCopy(array, arrayIndex, count, true);
        foreach (T item in this)
        {
            if (count-- == 0)
                break;
            array[arrayIndex++] = item;
        }
    }

    public void UnionWith(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        if (other == this)
            return;
        foreach (T item in other)
            Add(item);
    }

    public void UnionWith(T[] other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        for (int i = 0; i < other.Length; i++)
            Add(other[i]);
    }

    public void ExceptWith(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        if (other == this)
        {
            Clear();
            return;
        }
        foreach (T item in other)
            Remove(item);
    }

    public void IntersectWith(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        if (other == this)
            return;
        var retain = new HashSet<T>(other, Comparer);
        foreach (T item in this)
            if (!retain.Contains(item))
                Remove(item);
    }

    public void SymmetricExceptWith(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        if (other == this)
        {
            Clear();
            return;
        }
        var unique = new HashSet<T>(other, Comparer);
        foreach (T item in unique)
            if (!Remove(item))
                Add(item);
    }

    public bool Overlaps(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        foreach (T item in other)
            if (Contains(item))
                return true;
        return false;
    }

    public bool SetEquals(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        if (other == this)
            return true;
        var unique = new HashSet<T>(other, Comparer);
        if (unique.Count != Count)
            return false;
        foreach (T item in this)
            if (!unique.Contains(item))
                return false;
        return true;
    }

    public bool IsSubsetOf(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        var unique = new HashSet<T>(other, Comparer);
        if (Count > unique.Count)
            return false;
        foreach (T item in this)
            if (!unique.Contains(item))
                return false;
        return true;
    }

    public bool IsSupersetOf(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        foreach (T item in other)
            if (!Contains(item))
                return false;
        return true;
    }

    public bool IsProperSubsetOf(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        var unique = new HashSet<T>(other, Comparer);
        return Count < unique.Count && IsSubsetOf(unique);
    }

    public bool IsProperSupersetOf(IEnumerable<T> other)
    {
        if (other == null)
            throw new ArgumentNullException("other");
        var unique = new HashSet<T>(other, Comparer);
        return Count > unique.Count && IsSupersetOf(unique);
    }

    public Enumerator GetEnumerator() => new Enumerator(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    // See the note on the reference interface at the top of List.cs.
#if !NILFRAMEWORK_BINARY
    nilbcl::System.Collections.IEnumerator nilbcl::System.Collections.IEnumerable.GetEnumerator() =>
        (nilbcl::System.Collections.IEnumerator)(object)GetEnumerator();
#endif

    public struct Enumerator : IEnumerator<T>
    {
        private readonly HashSet<T> owner;
        private readonly int version;
        private Dictionary<T, byte>.Enumerator iterator;
        private int state;
        private T current;

        internal Enumerator(HashSet<T> owner)
        {
            this.owner = owner;
            version = owner.version;
            iterator = owner.items.GetEnumerator();
            state = 0;
            current = default!;
        }

        public T Current => current;
        object? Collections.IEnumerator.Current
        {
            get
            {
                if (state != 1)
                    throw new InvalidOperationException();
                return current;
            }
        }

        public bool MoveNext()
        {
            if (version != owner.version)
                throw new InvalidOperationException("Collection was modified.");
            state = 1;
            if (iterator.MoveNext())
            {
                current = iterator.Current.Key;
                return true;
            }
            state = 2;
            current = default!;
            return false;
        }

        public void Reset()
        {
            if (version != owner.version)
                throw new InvalidOperationException();
            iterator.Reset();
            state = 0;
            current = default!;
        }

        public void Dispose() { }
    }
}
