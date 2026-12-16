namespace System
{
    public interface IEquatable<T>
    {
        bool Equals(T? other);
    }
}

namespace System.Collections.Generic
{
    public interface IEqualityComparer<in T>
    {
        bool Equals(T? x, T? y);
        int GetHashCode(T obj);
    }

    public abstract class EqualityComparer<T> : IEqualityComparer<T>
    {
        private static readonly EqualityComparer<T> instance = new DefaultComparer();
        public static EqualityComparer<T> Default => instance;
        public abstract bool Equals(T? x, T? y);
        public abstract int GetHashCode(T obj);

        private sealed class DefaultComparer : EqualityComparer<T>
        {
            public override bool Equals(T? x, T? y)
            {
                object? left = x,
                    right = y;
                if (left == null)
                    return right == null;
                if (right == null)
                    return false;
                if (
                    NilFramework.CompilerServices.TypeTraits.Implements<T, IEquatable<T>>()
                    && left is IEquatable<T> equatable
                )
                    return equatable.Equals(y);
                // Unlike static Object.Equals, the default comparer must call
                // an override even when both references are the same object.
                return left.Equals(right);
            }

            public override int GetHashCode(T obj)
            {
                object? boxed = obj;
                return boxed == null ? 0 : boxed.GetHashCode();
            }
        }
    }
}
