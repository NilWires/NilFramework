using System;
using System.Collections;
using System.Collections.Generic;

namespace System.Linq;

public static class Enumerable
{
    public static int Count<T>(this IEnumerable<T> source)
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));
        if (source is ICollection<T> collection)
            return collection.Count;
        int count = 0;
        using (var iterator = source.GetEnumerator())
        {
            while (iterator.MoveNext())
                count = checked(count + 1);
        }
        return count;
    }

    public static IEnumerable<T> Except<T>(this IEnumerable<T> first, IEnumerable<T> second)
    {
        if (first == null)
            throw new ArgumentNullException(nameof(first));
        if (second == null)
            throw new ArgumentNullException(nameof(second));
        return new ExceptSequence<T>(first, second);
    }

    private sealed class ExceptSequence<T> : IEnumerable<T>
    {
        private readonly IEnumerable<T> first,
            second;

        internal ExceptSequence(IEnumerable<T> first, IEnumerable<T> second)
        {
            this.first = first;
            this.second = second;
        }

        public IEnumerator<T> GetEnumerator() => new ExceptIterator<T>(first, second);

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ExceptIterator<T> : IEnumerator<T>
    {
        private IEnumerable<T> first,
            second;
        private IEnumerator<T> iterator;
        private HashSet<T> seen;
        private T current;
        private bool initialized,
            valid,
            done;

        internal ExceptIterator(IEnumerable<T> first, IEnumerable<T> second)
        {
            this.first = first;
            this.second = second;
        }

        public T Current
        {
            get
            {
                if (!valid)
                    throw new InvalidOperationException("Enumerator is not positioned on an item.");
                return current;
            }
        }
        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (done)
                return false;
            valid = false;
            try
            {
                if (!initialized)
                {
                    seen = new HashSet<T>();
                    using (var other = second.GetEnumerator())
                    {
                        while (other.MoveNext())
                            seen.Add(other.Current);
                    }
                    iterator = first.GetEnumerator();
                    first = second = null;
                    initialized = true;
                }
                while (iterator.MoveNext())
                {
                    T value = iterator.Current;
                    if (seen.Add(value))
                    {
                        current = value;
                        valid = true;
                        return true;
                    }
                }
                Dispose();
                return false;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Reset() => throw new NotSupportedException();

        public void Dispose()
        {
            if (done)
                return;
            done = true;
            valid = false;
            var owned = iterator;
            iterator = null;
            first = second = null;
            seen = null;
            current = default(T);
            if (owned != null)
                owned.Dispose();
        }
    }
}
