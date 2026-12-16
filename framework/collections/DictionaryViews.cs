using System;

namespace System.Collections.Generic;

public partial class Dictionary<TKey, TValue>
{
    private KeyCollection? keys;
    private ValueCollection? values;
    public KeyCollection Keys => keys ?? (keys = new KeyCollection(this));
    public ValueCollection Values => values ?? (values = new ValueCollection(this));
    ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
    ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;

    public sealed class KeyCollection : ICollection<TKey>, IReadOnlyCollection<TKey>
    {
        private readonly Dictionary<TKey, TValue> owner;

        internal KeyCollection(Dictionary<TKey, TValue> owner)
        {
            this.owner = owner;
        }

        public int Count => owner.Count;
        public bool IsReadOnly => true;

        public bool Contains(TKey item) => owner.ContainsKey(item);

        void ICollection<TKey>.Add(TKey item)
        {
            throw new NotSupportedException("Collection is read-only.");
        }

        void ICollection<TKey>.Clear()
        {
            throw new NotSupportedException("Collection is read-only.");
        }

        bool ICollection<TKey>.Remove(TKey item)
        {
            throw new NotSupportedException("Collection is read-only.");
        }

        public void CopyTo(TKey[] array, int index)
        {
            CollectionStorage<TKey>.CheckCopy(array, index, Count, true);
            foreach (TKey item in this)
                array[index++] = item;
        }

        public Enumerator GetEnumerator() => new Enumerator(owner);

        IEnumerator<TKey> IEnumerable<TKey>.GetEnumerator() => GetEnumerator();

        Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public struct Enumerator : IEnumerator<TKey>
        {
            private Dictionary<TKey, TValue>.Enumerator iterator;
            private bool active;

            internal Enumerator(Dictionary<TKey, TValue> owner)
            {
                iterator = owner.GetEnumerator();
                active = false;
            }

            public TKey Current => iterator.Current.Key;
            object? Collections.IEnumerator.Current
            {
                get
                {
                    if (!active)
                        throw new InvalidOperationException();
                    return Current;
                }
            }

            public bool MoveNext()
            {
                active = iterator.MoveNext();
                return active;
            }

            public void Reset()
            {
                iterator.Reset();
                active = false;
            }

            public void Dispose() { }
        }
    }

    public sealed class ValueCollection : ICollection<TValue>, IReadOnlyCollection<TValue>
    {
        private readonly Dictionary<TKey, TValue> owner;

        internal ValueCollection(Dictionary<TKey, TValue> owner)
        {
            this.owner = owner;
        }

        public int Count => owner.Count;
        public bool IsReadOnly => true;

        public bool Contains(TValue item) => owner.ContainsValue(item);

        void ICollection<TValue>.Add(TValue item)
        {
            throw new NotSupportedException("Collection is read-only.");
        }

        void ICollection<TValue>.Clear()
        {
            throw new NotSupportedException("Collection is read-only.");
        }

        bool ICollection<TValue>.Remove(TValue item)
        {
            throw new NotSupportedException("Collection is read-only.");
        }

        public void CopyTo(TValue[] array, int index)
        {
            CollectionStorage<TValue>.CheckCopy(array, index, Count, true);
            foreach (TValue item in this)
                array[index++] = item;
        }

        public Enumerator GetEnumerator() => new Enumerator(owner);

        IEnumerator<TValue> IEnumerable<TValue>.GetEnumerator() => GetEnumerator();

        Collections.IEnumerator Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public struct Enumerator : IEnumerator<TValue>
        {
            private Dictionary<TKey, TValue>.Enumerator iterator;
            private bool active;

            internal Enumerator(Dictionary<TKey, TValue> owner)
            {
                iterator = owner.GetEnumerator();
                active = false;
            }

            public TValue Current => iterator.Current.Value;
            object? Collections.IEnumerator.Current
            {
                get
                {
                    if (!active)
                        throw new InvalidOperationException();
                    return Current;
                }
            }

            public bool MoveNext()
            {
                active = iterator.MoveNext();
                return active;
            }

            public void Reset()
            {
                iterator.Reset();
                active = false;
            }

            public void Dispose() { }
        }
    }
}
