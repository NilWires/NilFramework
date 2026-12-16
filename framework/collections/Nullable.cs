namespace System;

// The compiler implements CLR nullable boxing separately: this value is never
// itself boxed. Its ordinary fields use the existing struct/GC layout.
public struct Nullable<T>
    where T : struct
{
    private bool hasValue;
    private T value;

    public Nullable(T value)
    {
        this.value = value;
        hasValue = true;
    }

    public readonly bool HasValue => hasValue;
    public readonly T Value =>
        hasValue ? value : throw new InvalidOperationException("Nullable object must have a value.");

    public readonly T GetValueOrDefault() => value;

    public readonly T GetValueOrDefault(T defaultValue) => hasValue ? value : defaultValue;

    public override readonly bool Equals(object? other) => hasValue ? ((object)value).Equals(other) : other == null;

    public override readonly int GetHashCode() => hasValue ? ((object)value).GetHashCode() : 0;

    public override readonly string ToString() => hasValue ? ((object)value).ToString()! : string.Empty;

    public static implicit operator Nullable<T>(T value) => new Nullable<T>(value);

    public static explicit operator T(Nullable<T> value) => value.Value;
}

public static class Nullable
{
    public static NilFramework.CompilerServices.RuntimeType? GetUnderlyingType(
        NilFramework.CompilerServices.RuntimeType nullableType
    ) =>
        nullableType == null
            ? throw new ArgumentNullException(nameof(nullableType))
            : nullableType.NullableUnderlyingType;

    public static bool Equals<T>(T? left, T? right)
        where T : struct => left.Equals((object?)right);

    public static int Compare<T>(T? left, T? right)
        where T : struct =>
        left.HasValue
            ? right.HasValue
                ? NilFramework.CompilerServices.NullableComparison<T>.Compare(
                    left.GetValueOrDefault(),
                    right.GetValueOrDefault()
                )
                : 1
            : right.HasValue
                ? -1
                : 0;
}
