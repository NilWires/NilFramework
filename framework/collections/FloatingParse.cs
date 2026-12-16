using System;

namespace NilFramework.CompilerServices;

internal static partial class FloatingFormat
{
    public static double ParseDouble(string text)
    {
        if (text == null)
            throw new ArgumentNullException("s");
        if (!TryParseDouble(text, out double value))
            throw new FormatException("Invalid invariant floating point value.");
        return value;
    }

    public static float ParseSingle(string text)
    {
        if (text == null)
            throw new ArgumentNullException("s");
        if (!TryParseSingle(text, out float value))
            throw new FormatException("Invalid invariant floating point value.");
        return value;
    }

    public static bool TryParseDouble(string? text, out double value)
    {
        bool ok = TryParseBits(text, false, out ulong bits);
        value = BitConverter.Int64BitsToDouble(unchecked((long)bits));
        return ok;
    }

    public static bool TryParseSingle(string? text, out float value)
    {
        bool ok = TryParseBits(text, true, out ulong bits);
        value = BitConverter.Int32BitsToSingle(unchecked((int)bits));
        return ok;
    }

    private static bool AsciiWhite(char c) => c == ' ' || c >= '\t' && c <= '\r';

    private static bool ParseWhite(char c) =>
        AsciiWhite(c)
        || c == '\u0085'
        || c == '\u00a0'
        || c == '\u1680'
        || c >= '\u2000' && c <= '\u200a'
        || c == '\u2028'
        || c == '\u2029'
        || c == '\u202f'
        || c == '\u205f'
        || c == '\u3000';

    private static bool SpecialName(string text, int start, int end, string expected)
    {
        if (end - start != expected.Length)
            return false;
        for (int i = 0; i < expected.Length; i++)
        {
            char c = text[start + i];
            if (c >= 'a' && c <= 'z')
                c = (char)(c - 32);
            if (c != expected[i])
                return false;
        }
        return true;
    }

    private static bool TryParseBits(string? text, bool single, out ulong bits)
    {
        bits = 0;
        if (text == null)
            return false;
        int start = 0,
            end = text.Length;
        while (start < end && ParseWhite(text[start]))
            start++;
        while (end > start && ParseWhite(text[end - 1]))
            end--;
        bool negative = start < end && text[start] == '-';
        int signed = start < end && (negative || text[start] == '+') ? start + 1 : start;
        ulong sign = negative ? (single ? 0x80000000UL : 0x8000000000000000UL) : 0;
        ulong infinity = single ? 0x7f800000UL : 0x7ff0000000000000UL;
        if (SpecialName(text, signed, end, "NAN"))
        {
            bits = single ? 0xffc00000UL : 0xfff8000000000000UL;
            return true;
        }
        if (SpecialName(text, signed, end, "INFINITY"))
        {
            bits = sign | infinity;
            return true;
        }
        start = 0;
        end = text.Length;
        while (start < end && AsciiWhite(text[start]))
            start++;
        while (end > start && text[end - 1] == '\0')
            end--;
        while (end > start && AsciiWhite(text[end - 1]))
            end--;
        if (start == end)
            return false;
        negative = text[start] == '-';
        if (negative || text[start] == '+')
            start++;
        sign = negative ? (single ? 0x80000000UL : 0x8000000000000000UL) : 0;
        // Every IEEE midpoint has fewer than 800 significant decimal digits.
        // One sticky digit preserves the ordering of arbitrarily long tails.
        var digits = new char[text.Length < 801 ? text.Length : 801];
        int kept = 0,
            whole = 0,
            leading = 0;
        bool point = false,
            any = false,
            sticky = false;
        while (start < end)
        {
            char c = text[start];
            if (c >= '0' && c <= '9')
            {
                any = true;
                if (!point)
                    whole++;
                if (kept == 0 && c == '0')
                    leading++;
                else if (kept < 800)
                    digits[kept++] = c;
                else if (c != '0')
                    sticky = true;
                start++;
                continue;
            }
            if (c == '.' && !point)
            {
                point = true;
                start++;
                continue;
            }
            if (c == ',' && !point && any)
            {
                start++;
                continue;
            }
            break;
        }
        if (!any)
            return false;
        int exponent = 0;
        if (start < end && (text[start] == 'e' || text[start] == 'E'))
        {
            start++;
            bool minus = start < end && text[start] == '-';
            if (start < end && (minus || text[start] == '+'))
                start++;
            int before = start;
            while (start < end && text[start] >= '0' && text[start] <= '9')
            {
                if (exponent < 1000000)
                    exponent = exponent * 10 + text[start] - '0';
                start++;
            }
            if (start == before)
                return false;
            if (minus)
                exponent = -exponent;
        }
        if (start != end)
            return false;
        if (kept == 0)
        {
            bits = sign;
            return true;
        }
        long scale = (long)whole - leading + exponent;
        if (scale > (single ? 39 : 309))
        {
            bits = sign | infinity;
            return true;
        }
        if (scale < (single ? -45 : -323))
        {
            bits = sign;
            return true;
        }
        if (sticky)
            digits[kept++] = '1';
        while (kept > 1 && digits[kept - 1] == '0')
            kept--;
        var number = new DecimalNumber(digits, kept, (int)scale);
        bits = sign | NearestBits(number, single);
        return true;
    }

    private static double PowerTen(int exponent)
    {
        double result = 1,
            factor = 10;
        while (exponent != 0)
        {
            if ((exponent & 1) != 0)
                result *= factor;
            exponent >>= 1;
            if (exponent != 0)
                factor *= factor;
        }
        return result;
    }

    private static ulong Guess(DecimalNumber number, bool single)
    {
        int count = number.Count < 19 ? number.Count : 19;
        ulong first = 0;
        for (int i = 0; i < count; i++)
            first = first * 10 + (uint)(number.Digits[i] - '0');
        double value = first;
        int exponent = number.Point - count;
        if (exponent >= 0)
            value *= PowerTen(exponent);
        else
        {
            int power = -exponent;
            if (power > 308)
            {
                value /= 1e308;
                power -= 308;
            }
            value /= PowerTen(power);
        }
        return single ? SingleBits((float)value) : DoubleBits(value);
    }

    private static bool BelowUpper(DecimalNumber number, ulong bits, bool single)
    {
        int fractionBits = single ? 23 : 52,
            bias = single ? 127 : 1023;
        ulong fraction = bits & ((1UL << fractionBits) - 1);
        int code = (int)(bits >> fractionBits);
        ulong mantissa = code == 0 ? fraction : fraction | (1UL << fractionBits);
        int exponent = code == 0 ? 1 - bias - fractionBits : code - bias - fractionBits;
        int compared = Compare(number, Exact(mantissa * 2 + 1, exponent - 1));
        return compared < 0 || compared == 0 && (bits & 1) == 0;
    }

    private static ulong NearestBits(DecimalNumber number, bool single)
    {
        ulong maximum = single ? 0x7f7fffffUL : 0x7fefffffffffffffUL;
        ulong guess = Guess(number, single);
        if (guess > maximum)
            guess = maximum;
        for (int step = 0; step < 4; step++)
        {
            if (BelowUpper(number, guess, single))
            {
                if (guess == 0 || !BelowUpper(number, guess - 1, single))
                    return guess;
                guess--;
            }
            else
            {
                if (guess == maximum)
                    return maximum + 1;
                guess++;
            }
        }
        ulong low = guess > 64 ? guess - 64 : 0,
            high = guess > maximum - 64 ? maximum : guess + 64;
        if (low > 0 && BelowUpper(number, low - 1, single))
            low = 0;
        if (!BelowUpper(number, high, single))
        {
            if (high == maximum)
                return maximum + 1;
            high = maximum;
            if (!BelowUpper(number, high, single))
                return maximum + 1;
        }
        // Find the first IEEE value whose upper rounding boundary owns input.
        while (low < high)
        {
            ulong middle = low + (high - low) / 2;
            if (BelowUpper(number, middle, single))
                high = middle;
            else
                low = middle + 1;
        }
        return low;
    }
}
