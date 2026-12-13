using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace NilFramework.Tests.Collections;

public sealed class Item { public int Value; public Item? Next; public Item(int value) { Value = value; } }
public struct Record { public long Number; public Item? Reference; public double Reading; }
public struct EqualValue : IEquatable<EqualValue>
{
    public int Value;
    public bool Equals(EqualValue other) => Value % 7 == other.Value % 7;
    public override bool Equals(object? other) => other is EqualValue value && Equals(value);
    public override int GetHashCode() => Value % 7;
}
public class EqualObject
{
    public int Value;
    public override bool Equals(object? other) => other is EqualObject value && Value == value.Value;
    public override int GetHashCode() => Value;
}
public struct NestedEquality { public EqualValue Value; public string? Text; public double Number; }
public struct DualEquality : IEquatable<DualEquality>
{
    public int Value;
    public bool Equals(DualEquality other) => false;
    bool IEquatable<DualEquality>.Equals(DualEquality other) => Value % 7 == other.Value % 7;
    public override int GetHashCode() => Value % 7;
}
public struct AllocatingEquality
{
    public Item? Item;
    public override bool Equals(object? other) { var text = new string('q', 64); return text.Length == 64 && other is AllocatingEquality value && value.Item!.Value == Item!.Value; }
    public override int GetHashCode() { var text = new string('q', 64); return text.Length + Item!.Value; }
}
public struct NestedAllocation { public AllocatingEquality Value; public string? Tail; }
public sealed class FalseEquality
{
    public override bool Equals(object? other) => false;
    public override int GetHashCode() => -7;
}
public sealed class BaseEquality
{
    public override bool Equals(object? other) => base.Equals(other);
    public override int GetHashCode() => base.GetHashCode();
}
public sealed class NullEquality : IEquatable<NullEquality>
{
    public bool Equals(NullEquality? other) => other == null;
    public override int GetHashCode() => 0;
}
public class EqualityBase
{
    public override bool Equals(object? other) => other is EqualityBase;
    public override int GetHashCode() => 17;
}
public sealed class EqualityDerived : EqualityBase, IEquatable<EqualityBase>
{
    public bool Equals(EqualityBase? other) => false;
}
public sealed class ThrowingEquality
{
    public override bool Equals(object? other) { throw new ApplicationException("equality"); }
    public override int GetHashCode() { throw new ApplicationException("hash"); }
}
public struct ShortCircuitEquality { public int First; public ThrowingEquality? Second; }
public sealed class Collisions : IEqualityComparer<int>
{
    public bool ThrowHash, ThrowEquals;
    public bool Equals(int x, int y) { if (ThrowEquals) throw new ApplicationException("equals"); return x == y; }
    public int GetHashCode(int value) { if (ThrowHash) throw new ApplicationException("hash"); return -1; }
}
public sealed class NullComparer : IEqualityComparer<string?>
{
    public bool Equals(string? x, string? y) => (x == null || x == "") ? (y == null || y == "") : x == y;
    public int GetHashCode(string? value) => 0;
}
public struct DisposableValue : IDisposable { public int Value; public void Dispose() { Value += 7; } }
public struct ExplicitDisposableValue : IDisposable { public int Value; void IDisposable.Dispose() { Value += 11; } }
public struct DualDisposableValue : IDisposable
{
    public int Value;
    public void Dispose() { Value += 100; }
    void IDisposable.Dispose() { Value += 13; }
}
public struct CleanupEnumerable
{
    public Enumerator GetEnumerator() => new Enumerator();
    public struct Enumerator : IDisposable
    {
        private int index;
        public int Current => index;
        public bool MoveNext() { index++; return index < 4; }
        public void Dispose() { Cases.Disposals++; }
    }
}

public static class Cases
{
    private static int Mix(int hash, int value) => unchecked(hash * 31 + value);
    public static int Disposals;
    public static int EqualityEdges(int seed)
    {
        int hash = Equal(new DualEquality { Value = 3 }, new DualEquality { Value = 10 });
        hash = Mix(hash, Equal(new NestedAllocation { Value = new AllocatingEquality { Item = new Item(seed) }, Tail = "tail" },
            new NestedAllocation { Value = new AllocatingEquality { Item = new Item(seed) }, Tail = new string(new char[] { 't', 'a', 'i', 'l' }) }));
        object instance = new FalseEquality(); hash = Mix(hash, object.Equals(instance, instance) ? 1 : 0);
        hash = Mix(hash, instance.Equals(instance) ? 1 : 0);
        hash = Mix(hash, EqualityComparer<object>.Default.Equals(instance, instance) ? 1 : 0);
        hash = Mix(hash, EqualityComparer<NullEquality>.Default.Equals(new NullEquality(), null) ? 1 : 0);
        hash = Mix(hash, Equal<EqualityBase>(new EqualityDerived(), new EqualityDerived()));
        var identity = new BaseEquality(); hash = Mix(hash, Equal(identity, identity)); hash = Mix(hash, Equal(identity, new BaseEquality()));
        var error = new ThrowingEquality();
        object left = new ShortCircuitEquality { First = 1, Second = error };
        object right = new ShortCircuitEquality { First = 2, Second = new ThrowingEquality() };
        hash = Mix(hash, object.Equals(left, right) ? 1 : 0);
        right = new ShortCircuitEquality { First = 1, Second = new ThrowingEquality() };
        try { object.Equals(left, right); hash = Mix(hash, -100); } catch (ApplicationException e) { hash = Mix(hash, e.Message == "equality" ? 3 : -100); }
        try { ((object)error).GetHashCode(); hash = Mix(hash, -100); } catch (ApplicationException e) { hash = Mix(hash, e.Message == "hash" ? 5 : -100); }
        return hash;
    }
    public static int HashVersions(int seed)
    {
        var dictionary = new Dictionary<int, int>(); for (int i = 0; i < 3; i++) dictionary.Add(i, seed + i);
        var iterator = dictionary.GetEnumerator(); dictionary[1] = seed + 9; dictionary.Remove(2);
        int hash = seed, count = 0; while (iterator.MoveNext()) count++;
        hash = Mix(hash, count); iterator = dictionary.GetEnumerator(); dictionary.Clear(); hash = Mix(hash, iterator.MoveNext() ? 1 : 0);
        dictionary.Add(1, seed); iterator = dictionary.GetEnumerator(); dictionary.TryAdd(1, seed + 1);
        hash = Mix(hash, iterator.MoveNext() ? iterator.Current.Value : -100);
        dictionary.Add(2, seed); try { iterator.MoveNext(); hash = Mix(hash, -100); } catch (InvalidOperationException) { hash = Mix(hash, 3); }
        var set = new HashSet<int>(); set.Add(1); set.Add(2); var se = set.GetEnumerator(); set.Remove(1); set.Add(2);
        count = 0; while (se.MoveNext()) count++; hash = Mix(hash, count);
        se = set.GetEnumerator(); set.Clear(); hash = Mix(hash, se.MoveNext() ? 1 : 0);
        set.Add(7); se = set.GetEnumerator(); set.Add(8);
        try { se.MoveNext(); hash = Mix(hash, -100); } catch (InvalidOperationException) { hash = Mix(hash, 5); }
        return hash;
    }
    public static int DictionaryViews(int seed)
    {
        var dictionary = new Dictionary<int, int>(); dictionary.Add(1, seed); dictionary.Add(2, seed + 1);
        IDictionary<int, int> mutable = dictionary; IReadOnlyDictionary<int, int> view = dictionary;
        ICollection<KeyValuePair<int, int>> pairs = mutable;
        int hash = view.Count;
        foreach (int key in view.Keys) hash = unchecked(hash + key);
        foreach (int value in mutable.Values) hash = unchecked(hash + value);
        var keys = new int[2]; dictionary.Keys.CopyTo(keys, 0); hash = Mix(hash, keys[0] + keys[1]);
        hash = Mix(hash, pairs.Contains(new KeyValuePair<int, int>(1, seed)) ? 1 : 0);
        hash = Mix(hash, pairs.Remove(new KeyValuePair<int, int>(1, -999)) ? -100 : 1);
        hash = Mix(hash, pairs.Remove(new KeyValuePair<int, int>(1, seed)) ? 1 : 0);
        hash = Mix(hash, dictionary.Keys.Count);
        try { mutable.Keys.Add(7); hash = Mix(hash, -100); } catch (NotSupportedException) { hash = Mix(hash, 3); }
        pairs.Add(new KeyValuePair<int, int>(3, seed + 2)); hash = Mix(hash, dictionary[3]);
        return hash;
    }
    public static int SetInterfaces(int seed)
    {
        ISet<int> set = new HashSet<int>(); set.Add(seed); set.Add(seed + 1);
        var other = new List<int>(new int[] { seed, seed, seed + 1, seed + 2 });
        int hash = set.IsSubsetOf(other) ? 1 : 0;
        hash = Mix(hash, set.IsProperSubsetOf(other) ? 1 : 0); hash = Mix(hash, set.IsSupersetOf(other) ? 1 : 0);
        hash = Mix(hash, set.IsProperSupersetOf(new List<int>(new int[] { seed })) ? 1 : 0);
        ((ICollection<int>)set).Add(seed + 3); hash = Mix(hash, set.Count);
        var strings = new HashSet<string?>(new NullComparer()); strings.Add(null);
        hash = Mix(hash, strings.TryGetValue("", out string? found) && found == null ? 1 : 0);
        return hash;
    }
    // Collection initializers: the C# compiler accepts them only for a type it sees as IEnumerable.
    public static int Initializers(int seed)
    {
        var list = new List<int> { seed, 2 };
        var array = new System.Collections.ArrayList { "a", seed + 5, null };
        var map = new Dictionary<string, int> { { "one", 1 }, { "two", seed } };
        var indexed = new Dictionary<int, int> { [3] = seed, [4] = 9 };
        var set = new HashSet<int> { 3, 3, seed };
        var table = new System.Collections.Hashtable { { "k", seed + 7 } };
        int hash = 0;
        foreach (int value in list) hash = Mix(hash, value);
        foreach (object? item in array) if (item is int number) hash = Mix(hash, number);
        hash = Mix(hash, list.Count); hash = Mix(hash, array.Count);
        hash = Mix(hash, map["one"] + map["two"]); hash = Mix(hash, indexed[3] + indexed[4]);
        hash = Mix(hash, set.Count); return Mix(hash, (int)table["k"]!);
    }
    public static int NonGeneric(int seed)
    {
        var list = new System.Collections.ArrayList(); list.Add(seed); list.Add("same"); list.Add(null); list.Add(9000000000L);
        int hash = list.IndexOf(new string(new char[] { 's', 'a', 'm', 'e' }));
        hash = Mix(hash, list.Contains(null) ? 1 : 0); list.Remove("same");
        list.Insert(1, seed + 1); list.AddRange(list); list.Reverse(0, 2);
        var copy = list.ToArray(); hash = Mix(hash, (int)copy[0]!); hash = Mix(hash, list.Count);
        list.RemoveRange(1, 3); list.TrimToSize();
        var other = new System.Collections.ArrayList(list);
        hash = Mix(hash, other.Count); hash = Mix(hash, (long)other[other.Count - 1]! == 9000000000L ? 1 : 0);
        other.Clear(); return Mix(hash, other.Count);
    }
    public static int Search(int seed)
    {
        var list = new List<string?>(); list.Add(null); list.Add("same"); list.Add("same"); list.Add(null);
        IList<string?> mutable = list; ICollection<string?> collection = mutable;
        int hash = collection.IsReadOnly ? -100 : seed;
        hash = Mix(hash, mutable.IndexOf(new string(new char[] { 's', 'a', 'm', 'e' })));
        hash = Mix(hash, list.IndexOf(null, 1, 3));
        hash = Mix(hash, collection.Remove("same") ? 1 : 0); hash = Mix(hash, collection.Contains(null) ? 1 : 0);
        hash = Mix(hash, list.IndexOf("missing"));
        var queue = new Queue<double>(); queue.Enqueue(double.NaN); queue.Enqueue(3);
        hash = Mix(hash, queue.Contains(double.NaN) ? 1 : 0);
        var stack = new Stack<EqualValue>(); stack.Push(new EqualValue { Value = 3 });
        hash = Mix(hash, stack.Contains(new EqualValue { Value = 10 }) ? 1 : 0);
        return hash;
    }
    public static int Dictionary(int seed)
    {
        var comparer = new Collisions(); var dictionary = new Dictionary<int, long>(comparer);
        for (int i = 0; i < 23; i++) dictionary.Add(i, 9000000000L + seed + i);
        for (int i = 0; i < 23; i += 2) dictionary.Remove(i);
        for (int i = 30; i < 47; i++) dictionary.Add(i, seed + i);
        int hash = dictionary.Count;
        for (int i = 0; i < 51; i++) hash = Mix(hash, dictionary.TryGetValue(i, out long value) ? (int)value : -19);
        hash = Mix(hash, dictionary.TryAdd(1, -12) ? -100 : 1);
        dictionary[1] = seed;
        long sum = 0; int keys = 0;
        foreach (var pair in dictionary) { sum += pair.Value; keys += pair.Key; }
        hash = Mix(hash, (int)sum); hash = Mix(hash, keys);
        try { dictionary.Add(1, 8); hash = Mix(hash, -100); } catch (ArgumentException) { hash = Mix(hash, 3); }
        try { long ignored = dictionary[999]; hash = Mix(hash, -100); } catch (KeyNotFoundException) { hash = Mix(hash, 5); }
        comparer.ThrowHash = true;
        try { dictionary.Add(999, 8); hash = Mix(hash, -100); } catch (ApplicationException e) { hash = Mix(hash, e.Message == "hash" ? 7 : -100); }
        comparer.ThrowHash = false; comparer.ThrowEquals = true;
        try { dictionary.Remove(1); hash = Mix(hash, -100); } catch (ApplicationException e) { hash = Mix(hash, e.Message == "equals" ? 11 : -100); }
        comparer.ThrowEquals = false;
        hash = Mix(hash, dictionary.ContainsValue(seed) ? 1 : 0);
        dictionary.Clear(); dictionary.Add(7, seed); return Mix(hash, (int)dictionary[7]);
    }
    public static int DictionaryValues(int seed)
    {
        var dictionary = new Dictionary<EqualValue, Record>();
        var reference = new Item(seed);
        dictionary.Add(new EqualValue { Value = 3 }, new Record { Number = 9000000000L, Reference = reference, Reading = double.NaN });
        bool found = dictionary.TryGetValue(new EqualValue { Value = 10 }, out Record value);
        int hash = found && value.Reference == reference && value.Number == 9000000000L && value.Reading != value.Reading ? seed : -100;
        hash = Mix(hash, dictionary.Remove(new EqualValue { Value = 17 }, out value) ? value.Reference!.Value : -100);
        return Mix(hash, dictionary.Count);
    }
    public static int Sets(int seed)
    {
        var set = new HashSet<int>(new Collisions());
        for (int i = 0; i < 47; i++) set.Add(seed + i);
        for (int i = 0; i < 47; i += 3) set.Remove(seed + i);
        set.UnionWith(new List<int>(new int[] { seed, seed, seed + 50 }));
        set.IntersectWith(new List<int>(new int[] { seed, seed + 1, seed + 2, seed + 50 }));
        set.SymmetricExceptWith(new List<int>(new int[] { seed + 1, seed + 7, seed + 7 }));
        int sum = 0; foreach (int item in set) sum += item - seed;
        int hash = Mix(set.Count, sum);
        hash = Mix(hash, set.SetEquals(new List<int>(new int[] { seed, seed + 2, seed + 7, seed + 50 })) ? 1 : 0);
        set.ExceptWith(set); hash = Mix(hash, set.Count);
        return hash;
    }
    public static int NullSets(int seed)
    {
        var set = new HashSet<string?>(new NullComparer());
        int hash = seed;
        hash = Mix(hash, set.Add(null) ? 1 : 0); hash = Mix(hash, set.Add("") ? 1 : 0);
        hash = Mix(hash, set.Contains("") ? 1 : 0); hash = Mix(hash, set.Remove("") ? 1 : 0);
        set.Add(""); hash = Mix(hash, set.Add(null) ? 1 : 0); hash = Mix(hash, set.Count);
        var dictionary = new Dictionary<string, int>();
        try { dictionary.Add(null!, 7); hash = Mix(hash, -100); } catch (ArgumentNullException) { hash = Mix(hash, 3); }
        return hash;
    }
    private static int Equal<T>(T x, T y)
    {
        var comparer = EqualityComparer<T>.Default;
        if (!comparer.Equals(x, y)) return 0;
        return comparer.GetHashCode(x!) == comparer.GetHashCode(y!) ? 1 : -1000;
    }
    public static int Equality(int seed)
    {
        int hash = Equal(seed, seed);
        hash = Mix(hash, Equal((long)seed + 9000000000L, (long)seed + 9000000000L));
        hash = Mix(hash, Equal("same", new string(new char[] { 's', 'a', 'm', 'e' })));
        hash = Mix(hash, Equal<string?>(null, null));
        hash = Mix(hash, Equal<double>(0.0, -0.0));
        hash = Mix(hash, Equal(double.NaN, double.NaN)); hash = Mix(hash, Equal(float.NaN, float.NaN));
        hash = Mix(hash, Equal(new EqualValue { Value = 3 }, new EqualValue { Value = 10 }));
        hash = Mix(hash, Equal(new EqualObject { Value = seed }, new EqualObject { Value = seed }));
        hash = Mix(hash, Equal(new NestedEquality { Value = new EqualValue { Value = 3 }, Text = "same", Number = double.NaN },
            new NestedEquality { Value = new EqualValue { Value = 10 }, Text = new string(new char[] { 's', 'a', 'm', 'e' }), Number = double.NaN }));
        var item = new Item(seed);
        hash = Mix(hash, Equal(item, item)); hash = Mix(hash, Equal(new Item(seed), new Item(seed)));
        hash = Mix(hash, Equal<object>(seed, (long)seed));
        return hash;
    }
    private static int Sum(IEnumerable<int> sequence) { int result = 0; foreach (int value in sequence) result = Mix(result, value); return result; }
    public static int Interfaces(int seed)
    {
        var list = new List<int>(); for (int i = 0; i < 9; i++) list.Add(seed + i);
        IEnumerable<int> sequence = list;
        int hash = Sum(sequence);
        IReadOnlyList<int> view = list; hash = Mix(hash, view.Count); hash = Mix(hash, view[2]);
        var queue = new Queue<int>(sequence); var stack = new Stack<int>(sequence);
        hash = Mix(hash, Sum(queue)); hash = Mix(hash, Sum(stack));
        System.Collections.IEnumerator iterator = ((System.Collections.IEnumerable)list).GetEnumerator();
        try { object? ignored = iterator.Current; hash = Mix(hash, -100); } catch (InvalidOperationException) { hash = Mix(hash, 3); }
        while (iterator.MoveNext()) hash = Mix(hash, (int)iterator.Current!);
        iterator.Reset(); iterator.MoveNext(); hash = Mix(hash, (int)iterator.Current!);
        list.Add(99);
        try { iterator.Reset(); hash = Mix(hash, -100); } catch (InvalidOperationException) { hash = Mix(hash, 7); }
        ((IDisposable)iterator).Dispose();
        // A generic interface-returned enumerator is boxed and remains rooted across GC.
        using (IEnumerator<int> generic = sequence.GetEnumerator()) { generic.MoveNext(); hash = Mix(hash, generic.Current); }
        return hash;
    }
    public static int Ranges(int seed)
    {
        var list = new List<int>(new int[] { seed, 2, 3 });
        list.AddRange(new int[] { 4, 5 }); list.InsertRange(1, new int[] { 8, 9 });
        list.AddRange((IEnumerable<int>)list); list.InsertRange(2, (IEnumerable<int>)list);
        list.Reverse(); list.Reverse(2, 4);
        int hash = Sum(list); hash = Mix(hash, Sum(list.GetRange(3, 7)));
        var other = new List<int>((IEnumerable<int>)new Queue<int>(new int[] { 19, 23 }));
        list.AddRange((IEnumerable<int>)other); list.InsertRange(1, (IEnumerable<int>)other);
        return Mix(hash, Sum(list));
    }
    private static void DisposeValue<T>(ref T value) where T : struct, IDisposable { value.Dispose(); }
    public static int ConstrainedDispose(int seed)
    {
        var value = new DisposableValue { Value = seed }; DisposeValue(ref value);
        var explicitValue = new ExplicitDisposableValue { Value = seed }; DisposeValue(ref explicitValue);
        var dualValue = new DualDisposableValue { Value = seed }; DisposeValue(ref dualValue);
        int hash = Mix(Mix(value.Value, explicitValue.Value), dualValue.Value); Disposals = 0;
        foreach (int item in new CleanupEnumerable()) { hash = Mix(hash, item); break; }
        try { foreach (int item in new CleanupEnumerable()) { if (item == 2) throw new ApplicationException("body"); hash = Mix(hash, item); } }
        catch (ApplicationException e) { hash = Mix(hash, e.Message == "body" ? 101 : -1); }
        hash = Mix(hash, Disposals); Disposals = 0; return hash;
    }
    public static int List(int seed)
    {
        var list = new List<int>(seed & 3);
        for (int i = 0; i < 37 + (seed & 15); i++) list.Add(seed ^ (i * 13));
        list.Insert(0, 42); list.Insert(list.Count / 2, -17); list.Insert(list.Count, 91);
        list.RemoveAt(1); list.RemoveRange(3, 7); list[list.Count - 1] = 23;
        int hash = list.Count;
        foreach (int value in list) hash = Mix(hash, value);
        var copy = new int[list.Count + 3]; list.CopyTo(copy, 2);
        foreach (int value in copy) hash = Mix(hash, value);
        var snapshot = list.ToArray(); list[0] = 99;
        hash = Mix(hash, snapshot[0]);
        list.Capacity = list.Count + 20; list.TrimExcess();
        hash = Mix(hash, list.Capacity);
        list.Clear(); list.TrimExcess(); hash = Mix(hash, list.Capacity);
        list.Add(seed); return Mix(hash, list[0]);
    }

    public static int Queue(int seed)
    {
        var queue = new Queue<long>(5); int hash = seed;
        for (int round = 0; round < 7; round++)
        {
            for (int i = 0; i < 11; i++) queue.Enqueue(10000000000L + seed + round * 11 + i);
            for (int i = 0; i < 8; i++) hash = Mix(hash, (int)(queue.Dequeue() - 10000000000L));
        }
        foreach (long value in queue) hash = Mix(hash, (int)(value - 10000000000L));
        var copy = new long[queue.Count + 2]; queue.CopyTo(copy, 1);
        for (int i = 1; i < copy.Length - 1; i++) hash = Mix(hash, (int)(copy[i] - 10000000000L));
        var array = queue.ToArray(); hash = Mix(hash, (int)(array[0] - queue.Peek()));
        queue.EnsureCapacity(101); queue.TrimExcess();
        while (queue.TryDequeue(out long value)) hash = Mix(hash, (int)value);
        hash = Mix(hash, queue.TryPeek(out long empty) ? 1 : (int)empty);
        queue.Enqueue(seed); queue.Clear(); queue.TrimExcess(); queue.Enqueue(19);
        return Mix(hash, (int)queue.Dequeue());
    }

    public static int Stack(int seed)
    {
        var stack = new Stack<double>(3); int hash = seed;
        for (int i = 0; i < 43; i++) stack.Push(seed * 0.5 + i * 0.25);
        for (int i = 0; i < 13; i++) hash = Mix(hash, (int)(stack.Pop() * 4));
        foreach (double value in stack) hash = Mix(hash, (int)(value * 4));
        var array = stack.ToArray(); hash = Mix(hash, (int)(array[0] * 4));
        var copy = new double[stack.Count + 3]; stack.CopyTo(copy, 2);
        for (int i = 2; i < copy.Length - 1; i++) hash = Mix(hash, (int)(copy[i] * 4));
        stack.EnsureCapacity(101); stack.TrimExcess();
        while (stack.TryPop(out double value)) hash = Mix(hash, (int)(value * 4));
        hash = Mix(hash, stack.TryPeek(out double empty) ? 1 : (int)empty);
        stack.Push(seed); stack.Clear(); stack.TrimExcess(); stack.Push(2.5);
        return Mix(hash, (int)(stack.Peek() * 4));
    }

    public static int Values(int seed)
    {
        var list = new List<Record>(); var queue = new Queue<Record>(); var stack = new Stack<Record>();
        var references = new List<Item?>(); var words = new Queue<string?>(); var bytes = new Stack<byte>();
        for (int i = 0; i < 19; i++)
        {
            var item = new Item(seed + i); item.Next = item;
            var record = new Record { Number = 1234567890123L + i, Reference = item, Reading = i + 0.5 };
            list.Add(record); queue.Enqueue(record); stack.Push(record); references.Add(i == 3 ? null : item);
            words.Enqueue(i == 3 ? null : "word" + i); bytes.Push((byte)(i + 1));
        }
        int hash = seed;
        foreach (Record value in list) hash = Mix(hash, value.Reference!.Next!.Value + (int)(value.Number - 1234567890123L) + (int)(value.Reading * 2));
        while (queue.TryDequeue(out Record value)) hash = Mix(hash, value.Reference!.Value);
        while (stack.TryPop(out Record value)) hash = Mix(hash, (int)(value.Reading * 2));
        foreach (Item? value in references) hash = Mix(hash, value == null ? -1 : value.Value);
        while (words.TryDequeue(out string? word)) hash = Mix(hash, word == null ? -1 : word.Length);
        while (bytes.TryPop(out byte value)) hash = Mix(hash, value);
        list.RemoveRange(1, 17); list.Clear(); references.Clear();
        return hash;
    }

    public static int Enumerators(int seed)
    {
        int hash = seed; var list = new List<int>(); list.Add(1); list.Add(2);
        var le = list.GetEnumerator(); hash = Mix(hash, le.Current); le.MoveNext();
        var clone = le; list.EnsureCapacity(20); list.TrimExcess();
        hash = Mix(hash, le.MoveNext() ? le.Current : -1); hash = Mix(hash, clone.Current);
        list[0] = 3; try { le.MoveNext(); } catch (InvalidOperationException) { hash = Mix(hash, 101); }
        le = list.GetEnumerator(); list.RemoveRange(list.Count, 0);
        while (le.MoveNext()) hash = Mix(hash, le.Current);
        hash = Mix(hash, le.Current); list.Clear(); le = list.GetEnumerator(); list.Clear();
        try { le.MoveNext(); } catch (InvalidOperationException) { hash = Mix(hash, 102); }
        var queue = new Queue<int>(); queue.Enqueue(7); var qe = queue.GetEnumerator();
        try { int ignored = qe.Current; hash = Mix(hash, ignored); } catch (InvalidOperationException) { hash = Mix(hash, 103); }
        qe.MoveNext(); hash = Mix(hash, qe.Current); qe.MoveNext();
        try { int ignored = qe.Current; hash = Mix(hash, ignored); } catch (InvalidOperationException) { hash = Mix(hash, 104); }
        qe = queue.GetEnumerator(); queue.EnsureCapacity(20);
        try { qe.MoveNext(); } catch (InvalidOperationException) { hash = Mix(hash, 105); }
        qe = queue.GetEnumerator(); queue.TrimExcess();
        try { qe.MoveNext(); } catch (InvalidOperationException) { hash = Mix(hash, 106); }
        var stack = new Stack<int>(); stack.Push(9); var se = stack.GetEnumerator();
        try { int ignored = se.Current; hash = Mix(hash, ignored); } catch (InvalidOperationException) { hash = Mix(hash, 107); }
        stack.EnsureCapacity(20); stack.TrimExcess(); hash = Mix(hash, se.MoveNext() ? se.Current : -1);
        se.Dispose(); hash = Mix(hash, se.MoveNext() ? 1 : 0);
        se = stack.GetEnumerator(); stack.Pop();
        try { se.MoveNext(); } catch (InvalidOperationException) { hash = Mix(hash, 108); }
        return hash;
    }

    public static int Errors(int seed)
    {
        int hash = seed; var list = new List<int>(); var queue = new Queue<int>(); var stack = new Stack<int>();
        try { new List<int>(-1); } catch (ArgumentOutOfRangeException) { hash = Mix(hash, 1); }
        try { new Queue<int>(-1); } catch (ArgumentOutOfRangeException) { hash = Mix(hash, 2); }
        try { new Stack<int>(-1); } catch (ArgumentOutOfRangeException) { hash = Mix(hash, 3); }
        try { list.Insert(-1, 1); } catch (ArgumentOutOfRangeException) { hash = Mix(hash, 4); }
        try { list.RemoveAt(0); } catch (ArgumentOutOfRangeException) { hash = Mix(hash, 5); }
        try { list.RemoveRange(0, -1); } catch (ArgumentOutOfRangeException) { hash = Mix(hash, 6); }
        try { list.RemoveRange(1, 0); } catch (ArgumentException) { hash = Mix(hash, 7); }
        list.Add(17);
        try { list.Capacity = 0; } catch (ArgumentOutOfRangeException) { hash = Mix(hash, 8); }
        try { list.CopyTo(null!); } catch (ArgumentNullException) { hash = Mix(hash, 9); }
        try { list.CopyTo(new int[1], -1); } catch (ArgumentOutOfRangeException) { hash = Mix(hash, 10); }
        try { list.CopyTo(new int[1], int.MaxValue); } catch (ArgumentException) { hash = Mix(hash, 11); }
        try { list.CopyTo(int.MinValue, new int[1], 0, 1); } catch (ArgumentException) { hash = Mix(hash, 12); }
        try { queue.Dequeue(); } catch (InvalidOperationException) { hash = Mix(hash, 13); }
        try { queue.Peek(); } catch (InvalidOperationException) { hash = Mix(hash, 14); }
        try { stack.Pop(); } catch (InvalidOperationException) { hash = Mix(hash, 15); }
        try { stack.Peek(); } catch (InvalidOperationException) { hash = Mix(hash, 16); }
        try { stack.EnsureCapacity(-1); } catch (ArgumentOutOfRangeException) { hash = Mix(hash, 17); }
        queue.Enqueue(5); stack.Push(6);
        try { queue.CopyTo(new int[0], 0); } catch (ArgumentException) { hash = Mix(hash, 18); }
        try { stack.CopyTo(null!, 0); } catch (ArgumentNullException) { hash = Mix(hash, 19); }
        hash = Mix(hash, list[0]); hash = Mix(hash, queue.Dequeue()); hash = Mix(hash, stack.Pop());
        return hash;
    }

#if NILFRAMEWORK_COLLECTION_TEST
    [DllImport("nilframework", EntryPoint = "collection_collect", CallingConvention = CallingConvention.Cdecl)] private static extern void Collect();
    [DllImport("nilframework", EntryPoint = "collection_objects", CallingConvention = CallingConvention.Cdecl)] private static extern int Objects();
    [DllImport("nilframework", EntryPoint = "collection_pressure", CallingConvention = CallingConvention.Cdecl)] private static extern void Pressure();
    [DllImport("nilframework", EntryPoint = "collection_unpressure", CallingConvention = CallingConvention.Cdecl)] private static extern void Unpressure();
    private static List<Record>? retainedList;
    private static Queue<Record>? retainedQueue;
    private static Stack<Record>? retainedStack;
    private static Dictionary<int, Record>? retainedDictionary;
    private static HashSet<Item>? retainedSet;
    private static void CreateHashRetained()
    {
        retainedDictionary = new Dictionary<int, Record>(); retainedSet = new HashSet<Item>();
        for (int i = 0; i < 12; i++) {
            var value = new Item(i); value.Next = value; retainedDictionary.Add(i, new Record { Reference = value });
            var item = new Item(i); item.Next = item; retainedSet.Add(item);
        }
    }
    private static void DropHashRetained() { retainedDictionary!.Clear(); retainedSet!.Clear(); }
    private static void DropSomeHashRetained()
    {
        for (int i = 0; i < 3; i++) retainedDictionary!.Remove(i);
        var snapshot = new Item[retainedSet!.Count]; retainedSet.CopyTo(snapshot);
        for (int i = 0; i < 4; i++) retainedSet.Remove(snapshot[i]);
    }
    public static int HashLifetime(int seed)
    {
        CreateHashRetained(); Collect(); int before = Objects(); DropSomeHashRetained(); Collect(); int middle = Objects();
        DropHashRetained(); Collect(); int after = Objects();
        retainedDictionary = null; retainedSet = null; Collect();
        return before - middle == 7 && middle - after == 17 ? seed : -11;
    }
    public static int HashOom(int seed)
    {
        var comparer = new Collisions();
        var dictionary = new Dictionary<int, long>(3, comparer); var set = new HashSet<int>(3, comparer);
        for (int i = 0; i < 3; i++) { dictionary.Add(i, i); set.Add(i); }
        var de = dictionary.GetEnumerator(); var se = set.GetEnumerator(); int failures = 0;
        object left = new NestedEquality { Value = new EqualValue { Value = 3 } };
        object right = new NestedEquality { Value = new EqualValue { Value = 10 } };
        Pressure();
        try {
            try { dictionary.Add(7, 7); } catch (OutOfMemoryException) { failures++; }
            try { set.Add(7); } catch (OutOfMemoryException) { failures++; }
            try { object.Equals(left, right); } catch (OutOfMemoryException) { failures++; }
        }
        finally { Unpressure(); }
        bool valid = de.MoveNext() && se.MoveNext() && dictionary.Count == 3 && set.Count == 3;
        dictionary.Add(7, 7); set.Add(7);
        return failures == 3 && valid && dictionary[7] == 7 && set.Contains(7) && object.Equals(left, right) ? seed : -12;
    }
    private static void CreateRetained()
    {
        retainedList = new List<Record>(16); retainedQueue = new Queue<Record>(16); retainedStack = new Stack<Record>(16);
        for (int i = 0; i < 12; i++)
        {
            var first = new Item(i); first.Next = first; retainedList.Add(new Record { Reference = first });
            var second = new Item(i); second.Next = second; retainedQueue.Enqueue(new Record { Reference = second });
            var third = new Item(i); third.Next = third; retainedStack.Push(new Record { Reference = third });
        }
    }
    private static void DropRetained() { retainedList!.Clear(); retainedQueue!.Clear(); retainedStack!.Clear(); }
    private static void DropSomeRetained()
    {
        retainedList!.RemoveAt(0); retainedList.RemoveRange(0, 2);
        for (int i = 0; i < 3; i++) { retainedQueue!.Dequeue(); retainedStack!.Pop(); }
    }
    public static int Lifetime(int seed)
    {
        CreateRetained(); Collect(); int before = Objects(); DropSomeRetained(); Collect(); int middle = Objects();
        DropRetained(); Collect(); int after = Objects();
        retainedList = null; retainedQueue = null; retainedStack = null; Collect();
        return before - middle == 9 && middle - after == 27 ? seed : -1;
    }
    public static int Oom(int seed)
    {
        var list = new List<int>(1); var queue = new Queue<int>(1); var stack = new Stack<int>(1);
        list.Add(11); queue.Enqueue(12); stack.Push(13);
        var le = list.GetEnumerator(); var qe = queue.GetEnumerator(); var se = stack.GetEnumerator();
        int failures = 0;
        Pressure();
        try
        {
            try { list.Add(21); } catch (OutOfMemoryException) { failures++; }
            try { queue.Enqueue(22); } catch (OutOfMemoryException) { failures++; }
            try { stack.Push(23); } catch (OutOfMemoryException) { failures++; }
            try { list.Insert(0, 31); } catch (OutOfMemoryException) { failures++; }
        }
        finally { Unpressure(); }
        int valid = le.MoveNext() && le.Current == 11 && qe.MoveNext() && qe.Current == 12 && se.MoveNext() && se.Current == 13 ? 1 : 0;
        list.Add(21); queue.Enqueue(22); stack.Push(23);
        return failures == 4 && valid == 1 && list.Count == 2 && queue.Dequeue() == 12 && stack.Pop() == 23 ? seed : -2;
    }
#endif
}
