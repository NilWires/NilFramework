using System;

namespace System.Collections
{
    public interface IComparer
    {
        int Compare(object? x, object? y);
    }

    public interface IEqualityComparer
    {
        bool Equals(object? x, object? y);
        int GetHashCode(object obj);
    }

    public sealed class Comparer : IComparer
    {
        public static readonly Comparer Default = new Comparer();
        public static readonly Comparer DefaultInvariant = Default;

        public int Compare(object? x, object? y) => NilFramework.CompilerServices.ObjectComparison.Compare(x, y);
    }
}

namespace System.Collections.Generic
{
    public interface IComparer<in T>
    {
        int Compare(T? x, T? y);
    }

    public abstract class Comparer<T> : IComparer<T>
    {
        private static readonly Comparer<T> instance = new DefaultComparer();
        public static Comparer<T> Default => instance;

        public static Comparer<T> Create(Comparison<T> comparison)
        {
            if (comparison == null)
                throw new ArgumentNullException(nameof(comparison));
            return new DelegateComparer(comparison);
        }

        public abstract int Compare(T? x, T? y);

        private sealed class DelegateComparer : Comparer<T>
        {
            private readonly Comparison<T> comparison;

            public DelegateComparer(Comparison<T> comparison)
            {
                this.comparison = comparison;
            }

            public override int Compare(T? x, T? y) => comparison(x!, y!);
        }

        private sealed class DefaultComparer : Comparer<T>
        {
            public override int Compare(T? x, T? y) =>
                NilFramework.CompilerServices.ComparisonServices<T>.Compare(x!, y!);
        }
    }
}

namespace NilFramework.CompilerServices
{
    internal static class ComparisonServices<T>
    {
        // Closed numeric/enum instantiations become scalar LLVM comparisons.
        public static int Compare(T left, T right)
        {
            object? a = left,
                b = right;
            if (a == null)
                return b == null ? 0 : -1;
            if (b == null)
                return 1;
            if (a is IComparable<T> generic)
                return generic.CompareTo(right);
            return ObjectComparison.Compare(a, b);
        }
    }

    internal static class ObjectComparison
    {
        private static bool TryEnum(object a, object b, out int result)
        {
            result = 0;
            return false;
        }

        private static int Integers(long a, long b) =>
            a < b ? -1
            : a > b ? 1
            : 0;

        private static int Unsigned(ulong a, ulong b) =>
            a < b ? -1
            : a > b ? 1
            : 0;

        private static int Reals(double a, double b) =>
            a < b ? -1
            : a > b ? 1
            : a == b ? 0
            : double.IsNaN(a)
                ? double.IsNaN(b) ? 0
                    : -1
            : 1;

        public static int Ordinal(string a, string b)
        {
            int length = a.Length < b.Length ? a.Length : b.Length;
            for (int i = 0; i < length; i++)
                if (a[i] != b[i])
                    return a[i] - b[i];
            return a.Length - b.Length;
        }

        public static int Compare(object? a, object? b)
        {
            if (a == b)
                return 0;
            if (a == null)
                return -1;
            if (b == null)
                return 1;
            if (a is int && b is int)
                return Integers((int)a, (int)b);
            if (a is long && b is long)
                return Integers((long)a, (long)b);
            if (a is uint && b is uint)
                return Unsigned((uint)a, (uint)b);
            if (a is ulong && b is ulong)
                return Unsigned((ulong)a, (ulong)b);
            if (a is short && b is short)
                return Integers((short)a, (short)b);
            if (a is ushort && b is ushort)
                return Integers((ushort)a, (ushort)b);
            if (a is byte && b is byte)
                return Integers((byte)a, (byte)b);
            if (a is sbyte && b is sbyte)
                return Integers((sbyte)a, (sbyte)b);
            if (a is char && b is char)
                return Integers((char)a, (char)b);
            if (a is bool && b is bool)
                return (bool)a ? ((bool)b ? 0 : 1) : ((bool)b ? -1 : 0);
            if (a is double && b is double)
                return Reals((double)a, (double)b);
            if (a is float && b is float)
                return Reals((float)a, (float)b);
            if (a is string x && b is string y)
                return Ordinal(x, y);
            if (TryEnum(a, b, out int enumeration))
                return enumeration;
            if (a is IComparable left)
                return left.CompareTo(b);
            if (b is IComparable right)
            {
                int result = right.CompareTo(a);
                return result > 0 ? -1
                    : result < 0 ? 1
                    : 0;
            }
            throw new ArgumentException("At least one object must implement IComparable.");
        }
    }

    internal static class NullableOrder<T>
        where T : struct
    {
        public static int Compare(T? left, T? right) =>
            left.HasValue
                ? right.HasValue
                    ? ComparisonServices<T>.Compare(left.GetValueOrDefault(), right.GetValueOrDefault())
                    : 1
                : right.HasValue
                    ? -1
                    : 0;
    }

    internal static class ComparableValueOrder<T>
        where T : struct, IComparable<T>
    {
        public static int Compare(T left, T right) => left.CompareTo(right);
    }

    internal static class ComparableReferenceOrder<T>
        where T : class, IComparable<T>
    {
        public static int Compare(T? left, T? right) =>
            left == null
                ? right == null
                    ? 0
                    : -1
                : right == null
                    ? 1
                    : left.CompareTo(right);
    }

    internal static class StringOrder
    {
        public static int Compare(string? left, string? right) =>
            left == null
                ? right == null
                    ? 0
                    : -1
                : right == null
                    ? 1
                    : ObjectComparison.Ordinal(left, right);
    }
}
