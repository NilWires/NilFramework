#if !NILFRAMEWORK_BINARY
extern alias nilbcl;
#endif
using System;

namespace System.Collections.Generic;

public class KeyNotFoundException : SystemException
{
    public KeyNotFoundException()
        : base("The given key was not present in the dictionary.") { }

    public KeyNotFoundException(string message)
        : base(message) { }
}

public readonly struct KeyValuePair<TKey, TValue>
{
    private readonly TKey key;
    private readonly TValue value;

    public KeyValuePair(TKey key, TValue value)
    {
        this.key = key;
        this.value = value;
    }

    public TKey Key => key;
    public TValue Value => value;
}

/// <summary>Bounded open addressing; removed slots release both managed values.</summary>
#if NILFRAMEWORK_BINARY
public partial class Dictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
#else
public partial class Dictionary<TKey, TValue>
    : IDictionary<TKey, TValue>,
        IReadOnlyDictionary<TKey, TValue>,
        nilbcl::System.Collections.IEnumerable
#endif
{
    private struct Entry
    {
        public int State,
            Hash;
        public TKey Key;
        public TValue Value;
    }

    private Entry[] entries;
    private int count,
        used,
        version,
        mutation;
    private readonly IEqualityComparer<TKey> comparer;
    private readonly bool allowNullKeys;

    public Dictionary()
        : this(0, null) { }

    public Dictionary(int capacity)
        : this(capacity, null) { }

    public Dictionary(IEqualityComparer<TKey>? comparer)
        : this(0, comparer) { }

    public Dictionary(int capacity, IEqualityComparer<TKey>? comparer)
        : this(capacity, comparer, false) { }

    internal Dictionary(int capacity, IEqualityComparer<TKey>? comparer, bool allowNullKeys)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");
        this.comparer = comparer ?? EqualityComparer<TKey>.Default;
        this.allowNullKeys = allowNullKeys;
        entries = new Entry[Slots(capacity)];
    }

    public Dictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection)
        : this(collection, null) { }

    public Dictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection, IEqualityComparer<TKey>? comparer)
        : this(0, comparer)
    {
        if (collection == null)
            throw new ArgumentNullException("collection");
        foreach (var pair in collection)
            Add(pair.Key, pair.Value);
    }

    public int Count => count;
    public bool IsReadOnly => false;

    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);

    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) =>
        TryGetValue(item.Key, out TValue value) && EqualityComparer<TValue>.Default.Equals(value, item.Value);

    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item)
    {
        if (!TryGetValue(item.Key, out TValue value) || !EqualityComparer<TValue>.Default.Equals(value, item.Value))
            return false;
        return Remove(item.Key);
    }

    public IEqualityComparer<TKey> Comparer => comparer;

    private static int Slots(int capacity)
    {
        if (capacity == 0)
            return 0;
        // Keep at least one empty slot and a load factor <= 3/4.
        if (capacity > 805306368)
            throw new OutOfMemoryException();
        int slots = 4;
        while (capacity > slots - slots / 4)
            slots *= 2;
        return slots;
    }

    private int Hash(TKey key)
    {
        if ((object?)key == null)
        {
            if (allowNullKeys)
                return 0;
            throw new ArgumentNullException("key");
        }
        int before = mutation;
        int result = comparer.GetHashCode(key) & int.MaxValue;
        if (mutation != before)
            throw new InvalidOperationException("Comparer modified the dictionary.");
        return result;
    }

    private int Find(TKey key, int hash)
    {
        if (entries.Length == 0)
            return -1;
        int slot = hash & (entries.Length - 1),
            free = -1,
            before = mutation;
        for (int visited = 0; visited < entries.Length; visited++)
        {
            int state = entries[slot].State;
            if (state == 0)
                return ~(free < 0 ? slot : free);
            if (state == 2)
            {
                if (free < 0)
                    free = slot;
            }
            else if (entries[slot].Hash == hash)
            {
                bool equal = comparer.Equals(entries[slot].Key, key);
                if (mutation != before)
                    throw new InvalidOperationException("Comparer modified the dictionary.");
                if (equal)
                    return slot;
            }
            slot = (slot + 1) & (entries.Length - 1);
        }
        if (free >= 0)
            return ~free;
        throw new InvalidOperationException("Dictionary has no free slot.");
    }

    private void Resize(int slots)
    {
        var replacement = new Entry[slots];
        for (int i = 0; i < entries.Length; i++)
            if (entries[i].State == 1)
            {
                int next = entries[i].Hash & (slots - 1);
                while (replacement[next].State != 0)
                    next = (next + 1) & (slots - 1);
                replacement[next] = entries[i];
            }
        entries = replacement;
        used = count;
        mutation = unchecked(mutation + 1);
        version = unchecked(version + 1);
    }

    public int EnsureCapacity(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException("capacity");
        int slots = Slots(capacity);
        if (slots > entries.Length)
            Resize(slots);
        return entries.Length - entries.Length / 4;
    }

    public TValue this[TKey key]
    {
        get
        {
            int index = Find(key, Hash(key));
            if (index < 0)
                throw new KeyNotFoundException();
            return entries[index].Value;
        }
        set { Insert(key, value, 0); }
    }

    // mode 0 replaces, 1 rejects duplicates, 2 returns false for duplicates.
    private bool Insert(TKey key, TValue value, int mode)
    {
        int hash = Hash(key),
            index = Find(key, hash);
        if (index >= 0)
        {
            if (mode == 1)
                throw new ArgumentException("An item with the same key has already been added.");
            if (mode == 2)
                return false;
            entries[index].Value = value;
            mutation = unchecked(mutation + 1);
            return true;
        }
        if (entries.Length == 0 || used >= entries.Length - entries.Length / 4)
        {
            if (count == int.MaxValue)
                throw new OutOfMemoryException();
            int desired = Slots(count + 1);
            // Rehash at the same size when tombstones caused the pressure.
            Resize(desired < entries.Length ? entries.Length : desired);
            int slot = hash & (entries.Length - 1);
            while (entries[slot].State == 1)
                slot = (slot + 1) & (entries.Length - 1);
            index = ~slot;
        }
        index = ~index;
        if (entries[index].State == 0)
            used++;
        entries[index].Hash = hash;
        entries[index].Key = key;
        entries[index].Value = value;
        entries[index].State = 1;
        count++;
        version = unchecked(version + 1);
        mutation = unchecked(mutation + 1);
        return true;
    }

    public void Add(TKey key, TValue value)
    {
        Insert(key, value, 1);
    }

    public bool TryAdd(TKey key, TValue value) => Insert(key, value, 2);

    public bool ContainsKey(TKey key) => Find(key, Hash(key)) >= 0;

    public bool TryGetValue(TKey key, out TValue value)
    {
        int index = Find(key, Hash(key));
        value = index < 0 ? default! : entries[index].Value;
        return index >= 0;
    }

    internal bool TryGetStoredKey(TKey key, out TKey stored)
    {
        int index = Find(key, Hash(key));
        stored = index < 0 ? default! : entries[index].Key;
        return index >= 0;
    }

    public bool ContainsValue(TValue value)
    {
        var equality = EqualityComparer<TValue>.Default;
        for (int i = 0; i < entries.Length; i++)
            if (entries[i].State == 1 && equality.Equals(entries[i].Value, value))
                return true;
        return false;
    }

    public bool Remove(TKey key) => Remove(key, out _);

    public bool Remove(TKey key, out TValue value)
    {
        int index = Find(key, Hash(key));
        if (index < 0)
        {
            value = default!;
            return false;
        }
        value = entries[index].Value;
        entries[index] = default;
        entries[index].State = 2;
        count--;
        mutation = unchecked(mutation + 1);
        return true;
    }

    public void Clear()
    {
        for (int i = 0; i < entries.Length; i++)
            entries[i] = default;
        count = used = 0;
        mutation = unchecked(mutation + 1);
    }

    public void CopyTo(KeyValuePair<TKey, TValue>[] array, int index)
    {
        CollectionStorage<KeyValuePair<TKey, TValue>>.CheckCopy(array, index, count, true);
        foreach (var pair in this)
            array[index++] = pair;
    }

    public Enumerator GetEnumerator() => new Enumerator(this);

    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();

    Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    // See the note on the reference interface at the top of List.cs.
#if !NILFRAMEWORK_BINARY
    nilbcl::System.Collections.IEnumerator nilbcl::System.Collections.IEnumerable.GetEnumerator() =>
        (nilbcl::System.Collections.IEnumerator)(object)GetEnumerator();
#endif

    public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly Dictionary<TKey, TValue> owner;
        private readonly int version;
        private int index;
        private bool active;
        private KeyValuePair<TKey, TValue> current;

        internal Enumerator(Dictionary<TKey, TValue> owner)
        {
            this.owner = owner;
            version = owner.version;
            index = 0;
            active = false;
            current = default;
        }

        public KeyValuePair<TKey, TValue> Current => current;
        object Collections.IEnumerator.Current
        {
            get
            {
                if (!active)
                    throw new InvalidOperationException();
                return current;
            }
        }

        public bool MoveNext()
        {
            if (owner.version != version)
                throw new InvalidOperationException("Collection was modified.");
            while (index < owner.entries.Length)
            {
                int slot = index++;
                if (owner.entries[slot].State == 1)
                {
                    current = new KeyValuePair<TKey, TValue>(owner.entries[slot].Key, owner.entries[slot].Value);
                    active = true;
                    return true;
                }
            }
            current = default;
            active = false;
            return false;
        }

        public void Reset()
        {
            if (owner.version != version)
                throw new InvalidOperationException();
            index = 0;
            current = default;
            active = false;
        }

        public void Dispose() { }
    }
}
