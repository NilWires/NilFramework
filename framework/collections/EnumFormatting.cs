using System;

namespace NilFramework.CompilerServices;

// Metadata accessors are replaced only for closed enum instantiations. All
// string construction runs as ordinary managed code with normal GC roots.
internal static class EnumFormatting<T>
{
    private static int Count() => throw new NotSupportedException();

    private static ulong Value(int index) => throw new NotSupportedException();

    private static string Name(int index) => throw new NotSupportedException();

    private static int Width() => throw new NotSupportedException();

    private static bool Signed() => throw new NotSupportedException();

    private static bool Flags() => throw new NotSupportedException();

    private static ulong Bits(T value) =>
        throw new NotSupportedException("Enum formatting requires a closed enum type.");

    public static string FormatValue(T value, string? format) => Format(Bits(value), format);

    public static string Format(ulong bits, string? format)
    {
        char code = 'G';
        if (format != null && format.Length != 0)
        {
            if (format.Length != 1)
                throw new FormatException("Format string can be only G, g, X, x, F, f, D or d.");
            code = format[0];
        }
        int width = Width();
        ulong mask = width == 64 ? ulong.MaxValue : (1UL << width) - 1;
        bits &= mask;
        if (code == 'X' || code == 'x')
        {
            string text = "";
            const string digits = "0123456789ABCDEF";
            for (int i = width - 4; i >= 0; i -= 4)
                text = string.Concat(text, new string(digits[(int)((bits >> i) & 15)], 1));
            return text;
        }
        bool numeric = code == 'D' || code == 'd';
        if (!numeric && code != 'G' && code != 'g' && code != 'F' && code != 'f')
            throw new FormatException("Invalid enum format.");
        if (!numeric)
        {
            int count = Count();
            bool flags = Flags() || code == 'F' || code == 'f';
            if (flags && bits != 0)
            {
                for (int i = count - 1; i >= 0; i--)
                    if (Value(i) == bits)
                        return Name(i);
            }
            else
            {
                if (count <= 32 || flags)
                {
                    for (int i = 0; i < count; i++)
                        if (Value(i) == bits)
                            return Name(i);
                }
                else
                {
                    int low = 0,
                        high = count - 1;
                    while (low <= high)
                    {
                        int middle = low + ((high - low) >> 1);
                        ulong value = Value(middle);
                        if (value == bits)
                            return Name(middle);
                        if (value < bits)
                            low = middle + 1;
                        else
                            high = middle - 1;
                    }
                }
            }
            if (flags && bits != 0)
            {
                ulong remaining = bits;
                string result = "";
                for (int i = count - 1; i >= 0; i--)
                {
                    ulong value = Value(i);
                    if (value != 0 && (remaining & value) == value)
                    {
                        remaining &= ~value;
                        result = result.Length == 0 ? Name(i) : string.Concat(Name(i), string.Concat(", ", result));
                    }
                }
                if (remaining == 0)
                    return result;
            }
        }
        if (Signed() && (bits & (1UL << (width - 1))) != 0)
            return unchecked((long)(bits | ~mask)).ToString();
        return bits.ToString();
    }
}
