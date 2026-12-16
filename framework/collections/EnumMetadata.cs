using System;

namespace NilFramework.CompilerServices;

internal static class EnumMetadata<T>
    where T : struct, Enum
{
    private static int Count() => throw new NotSupportedException();

    private static int Width() => throw new NotSupportedException();

    private static bool Signed() => throw new NotSupportedException();

    private static int Fold(int scalar) => throw new NotSupportedException();

    private static ulong Value(int index) => throw new NotSupportedException();

    private static string Name(int index) => throw new NotSupportedException();

    private static ulong Bits(T value) => throw new NotSupportedException();

    private static T FromBits(ulong bits) => throw new NotSupportedException();

    private static ulong Mask() => Width() == 64 ? ulong.MaxValue : (1UL << Width()) - 1;

    public static string[] GetNames()
    {
        var result = new string[Count()];
        for (int i = 0; i < result.Length; i++)
            result[i] = Name(i);
        return result;
    }

    public static T[] GetValues()
    {
        var result = new T[Count()];
        for (int i = 0; i < result.Length; i++)
            result[i] = FromBits(Value(i));
        return result;
    }

    public static string? GetName(T value)
    {
        ulong bits = Bits(value) & Mask();
        for (int i = 0; i < Count(); i++)
            if (Value(i) == bits)
                return Name(i);
        return null;
    }

    public static bool IsDefined(T value)
    {
        ulong bits = Bits(value) & Mask();
        for (int i = 0; i < Count(); i++)
            if (Value(i) == bits)
                return true;
        return false;
    }

    public static string? GetNameBits(ulong bits)
    {
        ulong low = bits & Mask();
        if (Signed() && Width() < 64)
        {
            int shift = 64 - Width();
            if (unchecked((ulong)((long)(low << shift) >> shift)) != bits)
                return null;
        }
        else if (low != bits)
            return null;
        for (int i = 0; i < Count(); i++)
            if (Value(i) == low)
                return Name(i);
        return null;
    }

    public static object ParseBoxed(string value, bool ignoreCase) => Parse(value, ignoreCase);

    public static object? TryParseBoxed(string? value, bool ignoreCase) =>
        TryParse(value, ignoreCase, out T result) ? (object)result : null;

    public static T Parse(string value) => Parse(value, false);

    public static T Parse(string value, bool ignoreCase)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        int status = ParseCore(value, ignoreCase, out T result);
        if (status == 0)
            return result;
        if (status == 2)
            throw new OverflowException("Value is outside the enum underlying type.");
        bool empty = true;
        for (int i = 0; i < value.Length; i++)
            if (!White(value[i]))
            {
                empty = false;
                break;
            }
        if (empty)
            throw new ArgumentException("Value must contain enum information.", nameof(value));
        throw new ArgumentException("Requested enum value was not found.");
    }

    public static bool TryParse(string? value, out T result) => TryParse(value, false, out result);

    public static bool TryParse(string? value, bool ignoreCase, out T result) =>
        ParseCore(value, ignoreCase, out result) == 0;

    private static bool White(char c) =>
        c == ' '
        || c >= '\t' && c <= '\r'
        || c == '\u0085'
        || c == '\u00a0'
        || c == '\u1680'
        || c >= '\u2000' && c <= '\u200a'
        || c == '\u2028'
        || c == '\u2029'
        || c == '\u202f'
        || c == '\u205f'
        || c == '\u3000';

    private static bool EqualsName(string value, int start, int length, string name, bool ignoreCase)
    {
        if (length != name.Length)
            return false;
        for (int i = 0; i < length; i++)
        {
            int a = value[start + i],
                b = name[i];
            // Decode a pair even when its high surrogate is equal: supplementary
            // case pairs often differ only in their low surrogate.
            if (ignoreCase && a >= 0xd800 && a <= 0xdbff && b >= 0xd800 && b <= 0xdbff && i + 1 < length)
            {
                int lowA = value[start + i + 1],
                    lowB = name[i + 1];
                if (lowA >= 0xdc00 && lowA <= 0xdfff && lowB >= 0xdc00 && lowB <= 0xdfff)
                {
                    a = 0x10000 + ((a - 0xd800) << 10) + (lowA - 0xdc00);
                    b = 0x10000 + ((b - 0xd800) << 10) + (lowB - 0xdc00);
                    i++;
                }
            }
            if (a != b && (!ignoreCase || Fold(a) != Fold(b)))
                return false;
        }
        return true;
    }

    // Status: success / invalid text / numeric overflow. TryParse never leaves
    // a partially parsed enum in its out parameter.
    private static int ParseCore(string? text, bool ignoreCase, out T result)
    {
        result = FromBits(0);
        if (text == null)
            return 1;
        int start = 0,
            end = text.Length;
        while (start < end && White(text[start]))
            start++;
        if (start == end)
            return 1;
        char first = text[start];
        if (first == '+' || first == '-' || first >= '0' && first <= '9')
        {
            // Integer parsing permits ASCII trailing whitespace and trailing NULs;
            // named values use Unicode whitespace below, matching CLR's paths.
            while (end > start && text[end - 1] == '\0')
                end--;
            while (end > start && (text[end - 1] == ' ' || text[end - 1] >= '\t' && text[end - 1] <= '\r'))
                end--;
            bool negative = first == '-';
            int index = first == '+' || negative ? start + 1 : start;
            if (index == end)
                return 1;
            ulong limit = Signed() ? (negative ? 1UL << (Width() - 1) : (1UL << (Width() - 1)) - 1) : Mask();
            ulong number = 0;
            bool overflow = false;
            for (; index < end; index++)
            {
                char c = text[index];
                if (c < '0' || c > '9')
                    return 1;
                ulong digit = (ulong)(c - '0');
                if (number > (limit - digit) / 10)
                    overflow = true;
                if (!overflow)
                    number = number * 10 + digit;
            }
            if (overflow || negative && !Signed() && number != 0)
                return 2;
            result = FromBits((negative ? unchecked(0UL - number) : number) & Mask());
            return 0;
        }
        ulong combined = 0;
        while (start < end)
        {
            int stop = start;
            while (stop < end && text[stop] != ',')
                stop++;
            int left = start,
                right = stop;
            while (left < right && White(text[left]))
                left++;
            while (right > left && White(text[right - 1]))
                right--;
            bool found = false;
            if (left == right)
                return 1;
            for (int i = 0; i < Count(); i++)
                if (EqualsName(text, left, right - left, Name(i), ignoreCase))
                {
                    combined |= Value(i);
                    found = true;
                    break;
                }
            if (!found)
                return 1;
            if (stop == end)
            {
                result = FromBits(combined & Mask());
                return 0;
            }
            start = stop + 1;
            if (start == end)
                return 1;
        }
        return 1;
    }
}
