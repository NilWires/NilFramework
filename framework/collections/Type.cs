using System;

namespace NilFramework.CompilerServices;

// Closed-world identities owned by the existing context static-root mechanism.
// No loader, member reflection, assembly scan or new native object ABI.
public sealed class RuntimeType : System.Reflection.MemberInfo
{
    private readonly int id,
        flags,
        element,
        underlying;
    private readonly string name;
    private readonly string? ns,
        fullName;

    internal RuntimeType(int id, string name, string? ns, string? fullName, int flags, int element, int underlying)
    {
        this.id = id;
        this.name = name;
        this.ns = ns;
        this.fullName = fullName;
        this.flags = flags;
        this.element = element;
        this.underlying = underlying;
    }

    public override string Name => name;
    public string? Namespace => ns;
    public string? FullName =>
        fullName
        ?? throw new NotSupportedException(
            "Assembly-qualified constructed generic names are outside the bounded type profile."
        );
    public bool IsValueType => (flags & 1) != 0;
    public bool IsPrimitive => (flags & 2) != 0;
    public bool IsEnum => (flags & 4) != 0;
    public bool IsInterface => (flags & 8) != 0;
    public bool IsArray => (flags & 16) != 0;
    public bool IsGenericType => (flags & 32) != 0;
    internal bool IsIntegral => (flags & 128) != 0;
    internal int MetadataId => id;
    public bool IsClass => !IsValueType && !IsInterface;

    public bool IsAssignableFrom(RuntimeType? source) =>
        source != null && NilFramework.CompilerServices.TypeMetadata.Assignable(id, source.id);

    public bool IsInstanceOfType(object? value) => value != null && IsAssignableFrom(TypeMetadata.OfObject(value));

    public RuntimeType? GetElementType() =>
        element < 0 ? null : NilFramework.CompilerServices.TypeMetadata.Get(element);

    internal RuntimeType? NullableUnderlyingType =>
        (flags & 64) == 0 ? null : NilFramework.CompilerServices.TypeMetadata.Get(underlying);

    public RuntimeType GetEnumUnderlyingType() =>
        IsEnum
            ? NilFramework.CompilerServices.TypeMetadata.Get(underlying)
            : throw new ArgumentException("RuntimeType must be an enum.");

    public string[] GetEnumNames() =>
        IsEnum ? TypeMetadata.EnumNames(id) : throw new ArgumentException("Type must be an enum.");

    public Array GetEnumValues() =>
        IsEnum ? TypeMetadata.EnumValues(id) : throw new ArgumentException("Type must be an enum.");

    public string? GetEnumName(object value) => EnumTypeAlgorithms.GetName(this, value);

    public bool IsEnumDefined(object value) => EnumTypeAlgorithms.IsDefined(this, value);

    public RuntimeTypeHandle TypeHandle => new RuntimeTypeHandle(this);

    public static RuntimeType? GetTypeFromHandle(RuntimeTypeHandle handle) => handle.Value;

    public static TypeCode GetTypeCode(RuntimeType? type) =>
        type == null ? TypeCode.Empty : (TypeCode)TypeMetadata.Code(type.id);

    public static implicit operator RuntimeType?(System.Type? value) =>
        throw new NotSupportedException("Compiler canonical type identity intrinsic required.");

    public static bool operator ==(RuntimeType? left, RuntimeType? right) => ReferenceEquals(left, right);

    public static bool operator !=(RuntimeType? left, RuntimeType? right) => !ReferenceEquals(left, right);

    public override bool Equals(object? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => id;

    public override string ToString() => FullName!;
}

public readonly struct RuntimeTypeHandle
{
    internal readonly RuntimeType? Value;

    internal RuntimeTypeHandle(RuntimeType value)
    {
        Value = value;
    }

    public override bool Equals(object? other) => other is RuntimeTypeHandle handle && Value == handle.Value;

    public override int GetHashCode() => Value == null ? 0 : Value.GetHashCode();

    public static bool operator ==(RuntimeTypeHandle left, RuntimeTypeHandle right) => left.Value == right.Value;

    public static bool operator !=(RuntimeTypeHandle left, RuntimeTypeHandle right) => left.Value != right.Value;
}
