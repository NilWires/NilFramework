using System;

namespace NilFramework.CompilerServices;

public static class ByteFormatting
{
    public static string ToString(byte[] value)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        return ToString(value, 0, value.Length);
    }

    public static string ToString(byte[] value, int startIndex)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        return ToString(value, startIndex, value.Length - startIndex);
    }

    public static string ToString(byte[] value, int startIndex, int length)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        if (startIndex < 0 || (startIndex >= value.Length && startIndex > 0))
            throw new ArgumentOutOfRangeException(nameof(startIndex));
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (startIndex > value.Length - length)
            throw new ArgumentException("Invalid byte range.");
        if (length == 0)
            return string.Empty;
        if (length > int.MaxValue / 3)
            throw new ArgumentOutOfRangeException(nameof(length));
        const string digits = "0123456789ABCDEF";
        var text = new char[length * 3 - 1];
        for (int i = 0; i < length; i++)
        {
            byte b = value[startIndex + i];
            int at = i * 3;
            text[at] = digits[b >> 4];
            text[at + 1] = digits[b & 15];
            if (i + 1 < length)
                text[at + 2] = '-';
        }
        return new string(text);
    }
}
