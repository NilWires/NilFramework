using System;

namespace NilFramework.CompilerServices;

internal static class EnumTypeAlgorithms
{
    private static void Validate(RuntimeType enumType)
    {
        if (enumType == null)
            throw new ArgumentNullException(nameof(enumType));
        if (!enumType.IsEnum)
            throw new ArgumentException("Type must be an enum.", nameof(enumType));
    }

    public static string[] GetNames(RuntimeType enumType)
    {
        Validate(enumType);
        return enumType.GetEnumNames();
    }

    public static Array GetValues(RuntimeType enumType)
    {
        Validate(enumType);
        return enumType.GetEnumValues();
    }

    public static RuntimeType GetUnderlyingType(RuntimeType enumType)
    {
        Validate(enumType);
        return enumType.GetEnumUnderlyingType();
    }

    public static string? GetName(RuntimeType enumType, object value)
    {
        if (enumType == null)
            throw new ArgumentNullException(nameof(enumType));
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        var actual = TypeMetadata.OfObject(value);
        if (!actual.IsIntegral)
            throw new ArgumentException("Value must be an enum or integral value.", nameof(value));
        Validate(enumType);
        return TypeMetadata.EnumName(enumType.MetadataId, TypeMetadata.IntegralBits(value));
    }

    public static bool IsDefined(RuntimeType enumType, object value)
    {
        if (enumType == null)
            throw new ArgumentNullException(nameof(enumType));
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        Validate(enumType);
        if (value is string text)
        {
            foreach (string name in enumType.GetEnumNames())
                if (name == text)
                    return true;
            return false;
        }
        var actual = TypeMetadata.OfObject(value);
        if (!actual.IsIntegral)
            throw new InvalidOperationException("Value must be a string, enum or integral value.");
        if (actual.IsEnum ? actual != enumType : actual != enumType.GetEnumUnderlyingType())
            throw new ArgumentException("Value type does not match the enum underlying type.");
        return TypeMetadata.EnumName(enumType.MetadataId, TypeMetadata.IntegralBits(value)) != null;
    }

    public static object Parse(RuntimeType enumType, string value) => Parse(enumType, value, false);

    public static object Parse(RuntimeType enumType, string value, bool ignoreCase)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        Validate(enumType);
        return TypeMetadata.EnumParse(enumType.MetadataId, value, ignoreCase);
    }

    public static bool TryParse(RuntimeType enumType, string? value, out object? result) =>
        TryParse(enumType, value, false, out result);

    public static bool TryParse(RuntimeType enumType, string? value, bool ignoreCase, out object? result)
    {
        if (value == null)
        {
            result = null;
            return false;
        }
        Validate(enumType);
        result = TypeMetadata.EnumTryParse(enumType.MetadataId, value, ignoreCase);
        return result != null;
    }
}
