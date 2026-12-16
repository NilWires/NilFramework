using System;

namespace NilFramework.CompilerServices;

internal static class IntegerFormat
{
    public static string FormatByte(byte v, string? f) => Core(v, v, false, f);

    public static string FormatSByte(sbyte v, string? f) =>
        Core(unchecked((byte)v), v < 0 ? (ulong)(-(long)v) : (ulong)v, v < 0, f);

    public static string FormatInt16(short v, string? f) =>
        Core(unchecked((ushort)v), v < 0 ? (ulong)(-(long)v) : (ulong)v, v < 0, f);

    public static string FormatUInt16(ushort v, string? f) => Core(v, v, false, f);

    public static string FormatInt32(int v, string? f) =>
        Core(unchecked((uint)v), v < 0 ? unchecked(0UL - (ulong)(long)v) : (ulong)v, v < 0, f);

    public static string FormatUInt32(uint v, string? f) => Core(v, v, false, f);

    public static string FormatInt64(long v, string? f) =>
        Core(unchecked((ulong)v), v < 0 ? unchecked(0UL - (ulong)v) : (ulong)v, v < 0, f);

    public static string FormatUInt64(ulong v, string? f) => Core(v, v, false, f);

    private static string Core(ulong bits, ulong magnitude, bool negative, string? format)
    {
        char code = format == null || format.Length == 0 ? 'G' : format[0];
        int precision = -1;
        if (format != null && format.Length > 1)
        {
            precision = 0;
            for (int i = 1; i < format.Length; i++)
            {
                int d = format[i] - '0';
                if (d < 0 || d > 9 || precision > 9)
                    throw new FormatException("Precision is limited to 99.");
                precision = precision * 10 + d;
            }
        }
        char upper = code >= 'a' && code <= 'z' ? (char)(code - 32) : code;
        if (upper != 'X' && upper != 'D' && upper != 'G' && upper != 'N' && upper != 'F')
            throw new FormatException("Unsupported integer format.");
        if (upper == 'G' && precision > 0)
            throw new FormatException("Precision-qualified integer G is outside the compact profile.");
        bool hex = upper == 'X';
        ulong n = hex ? bits : magnitude;
        int count = 1;
        for (ulong t = n; t >= (hex ? 16UL : 10UL); t /= hex ? 16UL : 10UL)
            count++;
        int digits = (hex || upper == 'D') && precision > count ? precision : count;
        int decimals = upper == 'N' || upper == 'F' ? (precision < 0 ? 2 : precision) : 0;
        int commas = upper == 'N' ? (digits - 1) / 3 : 0;
        int sign = !hex && negative ? 1 : 0;
        var text = new char[sign + digits + commas + (decimals > 0 ? decimals + 1 : 0)];
        int position = sign + digits + commas;
        for (int i = 0; i < digits; i++)
        {
            if (upper == 'N' && i > 0 && i % 3 == 0)
                text[--position] = ',';
            int d = (int)(n % (hex ? 16UL : 10UL));
            n /= hex ? 16UL : 10UL;
            text[--position] = (char)(d < 10 ? '0' + d : (code == 'x' ? 'a' : 'A') + d - 10);
        }
        if (sign != 0)
            text[0] = '-';
        if (decimals > 0)
        {
            int start = sign + digits + commas;
            text[start] = '.';
            for (int i = 1; i <= decimals; i++)
                text[start + i] = '0';
        }
        return new string(text);
    }

    internal static string Group(string text)
    {
        int end = 0;
        while (end < text.Length && text[end] != '.')
            end++;
        int start = text[0] == '-' ? 1 : 0;
        int groups = (end - start - 1) / 3;
        if (groups <= 0)
            return text;
        var result = new char[text.Length + groups];
        int j = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (i > start && i < end && (end - i) % 3 == 0)
                result[j++] = ',';
            result[j++] = text[i];
        }
        return new string(result);
    }
}
