using System;

namespace NilFramework.CompilerServices;

// Invariant IEEE formatting. Binary-to-decimal conversion is exact; shortest
// output is selected against exact adjacent rounding boundaries, without libc.
internal static partial class FloatingFormat
{
    private static ulong DoubleBits(double value) => BitConverter.DoubleToUInt64Bits(value);

    private static uint SingleBits(float value) => BitConverter.SingleToUInt32Bits(value);

    private sealed class DecimalNumber
    {
        public readonly char[] Digits;
        public readonly int Count,
            Point;

        public DecimalNumber(char[] digits, int count, int point)
        {
            Digits = digits;
            Count = count;
            Point = point;
        }
    }

    public static string FormatDouble(double value, string? format)
    {
        ulong bits = DoubleBits(value),
            fraction = bits & 4503599627370495UL;
        int code = (int)((bits >> 52) & 2047);
        bool negative = (bits >> 63) != 0;
        if (code == 2047)
            return fraction != 0 ? "NaN"
                : negative ? "-Infinity"
                : "Infinity";
        ulong mantissa = code == 0 ? fraction : fraction | 4503599627370496UL;
        return Format(mantissa, code == 0 ? -1074 : code - 1075, negative, code > 1 && fraction == 0, 17, format);
    }

    public static string FormatSingle(float value, string? format)
    {
        uint bits = SingleBits(value),
            fraction = bits & 8388607U;
        int code = (int)((bits >> 23) & 255);
        bool negative = (bits >> 31) != 0;
        if (code == 255)
            return fraction != 0 ? "NaN"
                : negative ? "-Infinity"
                : "Infinity";
        ulong mantissa = code == 0 ? fraction : fraction | 8388608U;
        return Format(mantissa, code == 0 ? -149 : code - 150, negative, code > 1 && fraction == 0, 9, format);
    }

    private static string Format(
        ulong mantissa,
        int exponent,
        bool negative,
        bool asymmetric,
        int maxDigits,
        string? format
    )
    {
        char code = format == null || format.Length == 0 ? 'G' : format[0];
        int precision = -1;
        if (format != null && format.Length > 1)
        {
            precision = 0;
            for (int i = 1; i < format.Length; i++)
            {
                if (format[i] < '0' || format[i] > '9')
                    throw new FormatException("Invalid floating point format.");
                precision = precision * 10 + format[i] - '0';
                if (precision > 99)
                    throw new FormatException("Floating point precision exceeds the profile limit of 99.");
            }
        }
        char upper = code >= 'a' && code <= 'z' ? (char)(code - 32) : code;
        if (upper != 'G' && upper != 'R' && upper != 'E' && upper != 'F' && upper != 'N')
            throw new FormatException("Supported floating point formats are G, R, E, F and N.");
        var number = mantissa == 0 ? Zero() : Exact(mantissa, exponent);
        if (upper == 'F' || upper == 'N')
        {
            int digits = precision < 0 ? 2 : precision;
            string text = Fixed(Round(number, number.Point + digits), digits, negative);
            return upper == 'N' ? IntegerFormat.Group(text) : text;
        }
        if (upper == 'E')
        {
            int digits = precision < 0 ? 6 : precision;
            return Scientific(Round(number, digits + 1), digits, negative, code == 'e' ? 'e' : 'E', 3);
        }
        bool shortest = upper == 'R' || precision <= 0;
        var rounded = shortest
            ? (mantissa == 0 ? number : Shortest(number, mantissa, exponent, asymmetric, maxDigits))
            : Round(number, precision);
        int count = rounded.Count;
        while (count > 1 && rounded.Digits[count - 1] == '0')
            count--;
        rounded = new DecimalNumber(rounded.Digits, count, rounded.Point);
        int limit = shortest ? maxDigits : precision,
            scale = rounded.Point - 1;
        if (scale < -4 || scale >= limit)
            return Scientific(rounded, count - 1, negative, code >= 'a' && code <= 'z' ? 'e' : 'E', 2);
        return Fixed(rounded, count > rounded.Point ? count - rounded.Point : 0, negative);
    }

    private static DecimalNumber Zero() => new DecimalNumber(new[] { '0' }, 1, 1);

    private static DecimalNumber Exact(ulong mantissa, int exponent)
    {
        int power = exponent < 0 ? -exponent : exponent;
        int capacity = (20 + (exponent < 0 ? (power * 7 + 9) / 10 : power / 3 + 1) + 8) / 9;
        var blocks = new uint[capacity];
        int used = 0;
        do
        {
            blocks[used++] = (uint)(mantissa % 1000000000UL);
            mantissa /= 1000000000UL;
        } while (mantissa != 0);
        uint factor = exponent < 0 ? 5U : 2U;
        for (int step = 0; step < power; step++)
        {
            ulong carry = 0;
            for (int i = 0; i < used; i++)
            {
                ulong product = (ulong)blocks[i] * factor + carry;
                blocks[i] = (uint)(product % 1000000000UL);
                carry = product / 1000000000UL;
            }
            if (carry != 0)
                blocks[used++] = (uint)carry;
        }
        uint top = blocks[used - 1];
        int leading = 1;
        while (top >= 10)
        {
            top /= 10;
            leading++;
        }
        int count = (used - 1) * 9 + leading;
        var digits = new char[count];
        int position = count;
        for (int i = 0; i < used; i++)
        {
            uint part = blocks[i];
            int length = i == used - 1 ? leading : 9;
            for (int j = 0; j < length; j++)
            {
                digits[--position] = (char)('0' + part % 10);
                part /= 10;
            }
        }
        int point = count - (exponent < 0 ? power : 0);
        while (count > 1 && digits[count - 1] == '0')
            count--;
        return new DecimalNumber(digits, count, point);
    }

    private static bool Up(DecimalNumber number, int keep)
    {
        char next = number.Digits[keep];
        if (next > '5')
            return true;
        if (next < '5')
            return false;
        for (int i = keep + 1; i < number.Count; i++)
            if (number.Digits[i] != '0')
                return true;
        return keep > 0 && ((number.Digits[keep - 1] - '0') & 1) != 0;
    }

    private static DecimalNumber Prefix(DecimalNumber number, int keep, bool increment)
    {
        var digits = new char[keep + 1];
        for (int i = 0; i < keep; i++)
            digits[i] = number.Digits[i];
        int count = keep,
            point = number.Point;
        if (increment)
        {
            int i = keep - 1;
            while (i >= 0 && digits[i] == '9')
            {
                digits[i] = '0';
                i--;
            }
            if (i >= 0)
                digits[i]++;
            else
            {
                for (int j = keep; j > 0; j--)
                    digits[j] = digits[j - 1];
                digits[0] = '1';
                count++;
                point++;
            }
        }
        return new DecimalNumber(digits, count, point);
    }

    private static DecimalNumber Round(DecimalNumber number, int keep)
    {
        if (keep >= number.Count)
            return number;
        if (keep < 0)
            return Zero();
        if (keep == 0)
            return Up(number, 0) ? new DecimalNumber(new[] { '1' }, 1, number.Point + 1) : Zero();
        return Prefix(number, keep, Up(number, keep));
    }

    private static int Compare(DecimalNumber a, DecimalNumber b)
    {
        if (a.Point != b.Point)
            return a.Point < b.Point ? -1 : 1;
        int count = a.Count > b.Count ? a.Count : b.Count;
        for (int i = 0; i < count; i++)
        {
            char x = i < a.Count ? a.Digits[i] : '0',
                y = i < b.Count ? b.Digits[i] : '0';
            if (x != y)
                return x < y ? -1 : 1;
        }
        return 0;
    }

    private static bool Inside(DecimalNumber value, DecimalNumber low, DecimalNumber high, bool inclusive)
    {
        int left = Compare(value, low),
            right = Compare(value, high);
        return (left > 0 || inclusive && left == 0) && (right < 0 || inclusive && right == 0);
    }

    private static DecimalNumber Shortest(
        DecimalNumber number,
        ulong mantissa,
        int exponent,
        bool asymmetric,
        int maxDigits
    )
    {
        if (number.Count == 1)
            return number;
        var low = asymmetric ? Exact(mantissa * 4 - 1, exponent - 2) : Exact(mantissa * 2 - 1, exponent - 1);
        var high = Exact(mantissa * 2 + 1, exponent - 1);
        bool inclusive = (mantissa & 1) == 0;
        for (int keep = 1; keep <= maxDigits; keep++)
        {
            var candidate = Round(number, keep);
            if (Inside(candidate, low, high, inclusive))
                return candidate;
            if (keep < number.Count)
            {
                candidate = Prefix(number, keep, !Up(number, keep));
                if (Inside(candidate, low, high, inclusive))
                    return candidate;
            }
        }
        throw new InvalidOperationException("No round-trip decimal representation was found.");
    }

    private static char Digit(DecimalNumber number, int index) =>
        index >= 0 && index < number.Count ? number.Digits[index] : '0';

    private static string Fixed(DecimalNumber number, int fraction, bool negative)
    {
        int whole = number.Point > 0 ? number.Point : 1;
        var text = new char[(negative ? 1 : 0) + whole + (fraction > 0 ? fraction + 1 : 0)];
        int position = 0;
        if (negative)
            text[position++] = '-';
        for (int i = 0; i < whole; i++)
            text[position++] = number.Point > 0 ? Digit(number, i) : '0';
        if (fraction > 0)
        {
            text[position++] = '.';
            for (int i = 0; i < fraction; i++)
                text[position++] = Digit(number, number.Point + i);
        }
        return new string(text);
    }

    private static string Scientific(DecimalNumber number, int fraction, bool negative, char marker, int exponentWidth)
    {
        int exponent = number.Point - 1,
            magnitude = exponent < 0 ? -exponent : exponent,
            length = 1,
            part = magnitude;
        while (part >= 10)
        {
            part /= 10;
            length++;
        }
        if (length < exponentWidth)
            length = exponentWidth;
        var text = new char[(negative ? 1 : 0) + 1 + (fraction > 0 ? fraction + 1 : 0) + 2 + length];
        int position = 0;
        if (negative)
            text[position++] = '-';
        text[position++] = number.Digits[0];
        if (fraction > 0)
        {
            text[position++] = '.';
            for (int i = 0; i < fraction; i++)
                text[position++] = Digit(number, i + 1);
        }
        text[position++] = marker;
        text[position++] = exponent < 0 ? '-' : '+';
        int end = position + length;
        for (int i = end - 1; i >= position; i--)
        {
            text[i] = (char)('0' + magnitude % 10);
            magnitude /= 10;
        }
        return new string(text);
    }
}
