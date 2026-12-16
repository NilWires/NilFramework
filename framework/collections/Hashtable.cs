#if !NILFRAMEWORK_BINARY
extern alias nilbcl;
#endif
using System;using System.Collections.Generic;

namespace System.Collections;

#if NILFRAMEWORK_BINARY
public class Hashtable : IDictionary, ICloneable
#else
public class Hashtable : IDictionary, ICloneable, nilbcl::System.Collections.IEnumerable
#endif
{
    private readonly Dictionary<object, object?> entries;
    private readonly IEqualityComparer? comparer;
    private int version;
    private ICollection? keys,
        values;

    private sealed class EqualityAdapter : Generic.IEqualityComparer<object>
    {
        private readonly IEqualityComparer comparer;

        public EqualityAdapter(IEqualityComparer comparer)
        {
            this.comparer = comparer;
        }

        public new bool Equals(object? a, object? b) => comparer.Equals(a, b);

        public int GetHashCode(object key) => comparer.GetHashCode(key);
    }

    public Hashtable()
        : this(0, null) { }

    public Hashtable(int capacity)
        : this(capacity, null) { }

    public Hashtable(IEqualityComparer? comparer)
        : this(0, comparer) { }

    public Hashtable(int capacity, IEqualityComparer? comparer)
    {
        this.comparer = comparer;
        entries = new Dictionary<object, object?>(capacity, comparer == null ? null : new EqualityAdapter(comparer));
    }

    public Hashtable(IDictionary dictionary)
        : this(dictionary, null) { }

    public Hashtable(IDictionary dictionary, IEqualityComparer? comparer)
        : this(dictionary == null ? 0 : dictionary.Count, comparer)
    {
        if (dictionary == null)
            throw new ArgumentNullException(nameof(dictionary));
        var iterator = dictionary.GetEnumerator();
        while (iterator.MoveNext())
            Add(iterator.Key, iterator.Value);
    }

    public int Count => entries.Count;
    public bool IsReadOnly => false;
    public bool IsFixedSize => false;
    public bool IsSynchronized => false;
    public object SyncRoot => this;
    public object? this[object key]
    {
        get => entries.TryGetValue(key, out object? value) ? value : null;
        set
        {
            entries[key] = value;
            version = unchecked(version + 1);
        }
    }

    public void Add(object key, object? value)
    {
        entries.Add(key, value);
        version = unchecked(version + 1);
    }

    public void Remove(object key)
    {
        if (entries.Remove(key))
            version = unchecked(version + 1);
    }

    public void Clear()
    {
        if (Count == 0)
            return;
        entries.Clear();
        version = unchecked(version + 1);
    }

    public bool Contains(object key) => entries.ContainsKey(key);

    public bool ContainsKey(object key) => entries.ContainsKey(key);

    public bool ContainsValue(object? value) => entries.ContainsValue(value);

    public ICollection Keys => keys ?? (keys = new View(this, true));
    public ICollection Values => values ?? (values = new View(this, false));

    public object Clone() => new Hashtable(this, comparer);

    public void CopyTo(Array array, int index)
    {
        CheckCopy(array, index);
        var snapshot = new DictionaryEntry[Count];
        int i = 0;
        var iterator = GetEnumerator();
        while (iterator.MoveNext())
            snapshot[i++] = iterator.Entry;
        Array.Copy(snapshot, 0, array, index, snapshot.Length);
    }

    private void CheckCopy(Array array, int index)
    {
        if (array == null)
            throw new ArgumentNullException(nameof(array));
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (index > array.Length || Count > array.Length - index)
            throw new ArgumentException("Destination array was not long enough.");
    }

    public IDictionaryEnumerator GetEnumerator() => new Enumerator(this, 0);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    // See the note on the reference interface at the top of List.cs.
#if !NILFRAMEWORK_BINARY
    nilbcl::System.Collections.IEnumerator nilbcl::System.Collections.IEnumerable.GetEnumerator() =>
        (nilbcl::System.Collections.IEnumerator)(object)GetEnumerator();
#endif

    private sealed class Enumerator : IDictionaryEnumerator
    {
        private readonly Hashtable owner;
        private readonly int version,
            mode;
        private Dictionary<object, object?>.Enumerator iterator;
        private bool active;

        public Enumerator(Hashtable owner, int mode)
        {
            this.owner = owner;
            version = owner.version;
            iterator = owner.entries.GetEnumerator();
            this.mode = mode;
        }

        private void Check()
        {
            if (version != owner.version)
                throw new InvalidOperationException("Collection was modified.");
        }

        private void CurrentCheck()
        {
            if (!active)
                throw new InvalidOperationException("Enumeration has not started or has finished.");
        }

        public DictionaryEntry Entry
        {
            get
            {
                CurrentCheck();
                return new DictionaryEntry(iterator.Current.Key, iterator.Current.Value);
            }
        }
        public object Key
        {
            get
            {
                CurrentCheck();
                return iterator.Current.Key;
            }
        }
        public object? Value
        {
            get
            {
                CurrentCheck();
                return iterator.Current.Value;
            }
        }
        public object? Current =>
            mode == 1 ? Key
            : mode == 2 ? Value
            : (object)Entry;

        public bool MoveNext()
        {
            Check();
            active = iterator.MoveNext();
            return active;
        }

        public void Reset()
        {
            Check();
            iterator.Reset();
            active = false;
        }
    }

    private sealed class View : ICollection
    {
        private readonly Hashtable owner;
        private readonly bool key;

        public View(Hashtable owner, bool key)
        {
            this.owner = owner;
            this.key = key;
        }

        public int Count => owner.Count;
        public bool IsSynchronized => false;
        public object SyncRoot => owner.SyncRoot;

        public IEnumerator GetEnumerator() => new Enumerator(owner, key ? 1 : 2);

        public void CopyTo(Array array, int index)
        {
            owner.CheckCopy(array, index);
            var snapshot = new object?[Count];
            int i = 0;
            var iterator = GetEnumerator();
            while (iterator.MoveNext())
                snapshot[i++] = iterator.Current;
            Array.Copy(snapshot, 0, array, index, snapshot.Length);
        }
    }
}
