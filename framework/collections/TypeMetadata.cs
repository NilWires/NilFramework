using System;

namespace NilFramework.CompilerServices;

internal static class TypeMetadata
{
    private static readonly RuntimeType?[] cache = new RuntimeType?[Count()];

    private static int Count() => 0;

    private static string Name(int id) => throw new NotSupportedException();

    private static string? Namespace(int id) => throw new NotSupportedException();

    private static string? FullName(int id) => throw new NotSupportedException();

    private static int Flags(int id) => 0;

    private static int Element(int id) => -1;

    private static int Underlying(int id) => -1;

    internal static int Code(int id) => throw new NotSupportedException("Compiler type-code metadata required.");

    internal static bool Assignable(int target, int source) => false;

    private static Array NewArray(int id, int length) => throw new NotSupportedException();

    internal static Array CreateArray(RuntimeType type, int length)
    {
        if (type == null)
            throw new ArgumentNullException("type");
        if (length < 0)
            throw new ArgumentOutOfRangeException("length");
        return NewArray(type.MetadataId, length);
    }

    internal static string[] EnumNames(int id) => throw new NotSupportedException();

    internal static Array EnumValues(int id) => throw new NotSupportedException();

    internal static string? EnumName(int id, ulong bits) => throw new NotSupportedException();

    internal static object EnumParse(int id, string value, bool ignoreCase) => throw new NotSupportedException();

    internal static object? EnumTryParse(int id, string? value, bool ignoreCase) => throw new NotSupportedException();

    internal static ulong IntegralBits(object value) => throw new NotSupportedException();

    private static int ObjectId(object value) => throw new NotSupportedException();

    internal static RuntimeType OfObject(object value)
    {
        if (value == null)
            throw new NullReferenceException();
        return Get(ObjectId(value));
    }

    internal static RuntimeType Get(int id)
    {
        if ((uint)id >= (uint)cache.Length)
            throw new ArgumentException("Unknown type handle.");
        return cache[id]
            ?? (
                cache[id] = new RuntimeType(
                    id,
                    Name(id),
                    Namespace(id),
                    FullName(id),
                    Flags(id),
                    Element(id),
                    Underlying(id)
                )
            );
    }

    public static RuntimeTypeHandle Handle(int id) => new RuntimeTypeHandle(Get(id));
}
