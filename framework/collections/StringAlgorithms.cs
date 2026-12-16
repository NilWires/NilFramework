using System;

namespace NilFramework.CompilerServices;

// UTF-16 ordinal operations. No culture data or native/runtime extensions.
internal static class StringAlgorithms
{
    private static int LowerScalar(int value) =>
        throw new NotSupportedException("Compiler Unicode casing intrinsic required.");

    private static int UpperScalar(int value) =>
        throw new NotSupportedException("Compiler Unicode casing intrinsic required.");

    internal static string ToLower(string text) => Case(text, false);

    internal static string ToUpper(string text) => Case(text, true);

    internal static string ToLowerInvariant(string text) => Case(text, false);

    internal static string ToUpperInvariant(string text) => Case(text, true);

    private static string Case(string text, bool upper)
    {
        char[] chars = null;
        for (int i = 0; i < text.Length; i++)
        {
            int scalar = text[i],
                width = 1;
            if (
                scalar >= 0xd800
                && scalar <= 0xdbff
                && i + 1 < text.Length
                && text[i + 1] >= 0xdc00
                && text[i + 1] <= 0xdfff
            )
            {
                scalar = 0x10000 + ((scalar - 0xd800) << 10) + (text[i + 1] - 0xdc00);
                width = 2;
            }
            int mapped = upper ? UpperScalar(scalar) : LowerScalar(scalar);
            if (mapped != scalar)
            {
                if (chars == null)
                    chars = text.ToCharArray();
                if (width == 1)
                    chars[i] = (char)mapped;
                else
                {
                    mapped -= 0x10000;
                    chars[i] = (char)(0xd800 + (mapped >> 10));
                    chars[i + 1] = (char)(0xdc00 + (mapped & 1023));
                }
            }
            i += width - 1;
        }
        return chars == null ? text : new string(chars);
    }

    internal static int LastIndexOf(string text, char value)
    {
        for (int i = text.Length - 1; i >= 0; i--)
            if (text[i] == value)
                return i;
        return -1;
    }

    internal static int LastIndexOf(string text, string value)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        for (int i = text.Length - value.Length; i >= 0; i--)
            if (Match(text, value, i))
                return i;
        return -1;
    }

    private static bool WhiteSpace(char c) =>
        c >= '\t' && c <= '\r'
        || c == ' '
        || c == '\u0085'
        || c == '\u00a0'
        || c == '\u1680'
        || c >= '\u2000' && c <= '\u200a'
        || c == '\u2028'
        || c == '\u2029'
        || c == '\u202f'
        || c == '\u205f'
        || c == '\u3000';

    private static bool InSet(char c, char[] chars)
    {
        if (chars == null || chars.Length == 0)
            return WhiteSpace(c);
        for (int i = 0; i < chars.Length; i++)
            if (chars[i] == c)
                return true;
        return false;
    }

    internal static int CompareTo(string text, string value) => CompareOrdinal(text, value);

    internal static int CompareTo(string text, object value)
    {
        if (value == null)
            return 1;
        var other = value as string;
        if (other == null)
            throw new ArgumentException("Object must be a String.");
        return CompareOrdinal(text, other);
    }

    private static string TrimCore(string text, char[] chars, bool left, bool right)
    {
        int start = 0,
            end = text.Length;
        if (left)
            while (start < end && InSet(text[start], chars))
                start++;
        if (right)
            while (end > start && InSet(text[end - 1], chars))
                end--;
        return start == 0 && end == text.Length ? text
            : end == start ? ""
            : text.Substring(start, end - start);
    }

    internal static string Trim(string text) => TrimCore(text, null, true, true);

    internal static string Trim(string text, char[] chars) => TrimCore(text, chars, true, true);

    internal static string Trim(string text, char c) => TrimCore(text, new[] { c }, true, true);

    internal static string TrimStart(string text) => TrimCore(text, null, true, false);

    internal static string TrimStart(string text, char[] chars) => TrimCore(text, chars, true, false);

    internal static string TrimStart(string text, char c) => TrimCore(text, new[] { c }, true, false);

    internal static string TrimEnd(string text) => TrimCore(text, null, false, true);

    internal static string TrimEnd(string text, char[] chars) => TrimCore(text, chars, false, true);

    internal static string TrimEnd(string text, char c) => TrimCore(text, new[] { c }, false, true);

    internal static string[] Split(string text, char[] separator) => Split(text, separator, int.MaxValue);

    internal static string[] Split(string text, char separator, StringSplitOptions options) =>
        Split(text, new[] { separator }, int.MaxValue, options);

    internal static string[] Split(string text, char separator, int count, StringSplitOptions options) =>
        Split(text, new[] { separator }, count, options);

    internal static string[] Split(string text, char[] separator, StringSplitOptions options) =>
        Split(text, separator, int.MaxValue, options);

    internal static string[] Split(string text, char[] separator, int count, StringSplitOptions options)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if ((options & ~(StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) != 0)
            throw new ArgumentException("Invalid split options.", nameof(options));
        if (options == StringSplitOptions.None)
            return Split(text, separator, count);
        if (count == 0)
            return new string[0];
        bool remove = (options & StringSplitOptions.RemoveEmptyEntries) != 0,
            trim = (options & StringSplitOptions.TrimEntries) != 0;
        if (count == 1)
        {
            string whole = trim ? Trim(text) : text;
            return remove && whole.Length == 0 ? new string[0] : new[] { whole };
        }
        int slots = 1;
        for (int i = 0; i < text.Length && slots < count; i++)
            if (InSet(text[i], separator))
                slots++;
        var result = new string[slots];
        int start = 0,
            used = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !InSet(text[i], separator))
                continue;
            int tokenStart = start;
            string part = text.Substring(start, i - start);
            start = i + 1;
            if (trim)
                part = Trim(part);
            if (remove && part.Length == 0)
                continue;
            if (used == count - 1)
            {
                part = text.Substring(tokenStart);
                result[used++] = trim ? Trim(part) : part;
                break;
            }
            result[used++] = part;
        }
        if (used == slots)
            return result;
        var exact = new string[used];
        for (int i = 0; i < used; i++)
            exact[i] = result[i];
        return exact;
    }

    internal static string[] Split(string text, char[] separator, int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (count == 0)
            return new string[0];
        int parts = 1;
        for (int i = 0; i < text.Length && parts < count; i++)
            if (InSet(text[i], separator))
                parts++;
        if (parts == 1)
            return new[] { text };
        var result = new string[parts];
        int start = 0,
            index = 0;
        for (int i = 0; i < text.Length && index < parts - 1; i++)
            if (InSet(text[i], separator))
            {
                result[index++] = text.Substring(start, i - start);
                start = i + 1;
            }
        result[index] = text.Substring(start, text.Length - start);
        return result;
    }

    internal static int CompareOrdinal(string left, string right)
    {
        if (ReferenceEquals(left, right))
            return 0;
        if (left == null)
            return -1;
        if (right == null)
            return 1;
        int length = left.Length < right.Length ? left.Length : right.Length;
        for (int i = 0; i < length; i++)
        {
            int difference = left[i] - right[i];
            if (difference != 0)
                return difference;
        }
        return left.Length - right.Length;
    }

    private static void Range(string text, int start, int count)
    {
        if (start < 0 || start > text.Length)
            throw new ArgumentOutOfRangeException("startIndex");
        if (count < 0 || count > text.Length - start)
            throw new ArgumentOutOfRangeException("count");
    }

    private static bool Match(string text, string value, int at)
    {
        for (int i = 0; i < value.Length; i++)
            if (text[at + i] != value[i])
                return false;
        return true;
    }

    internal static bool StartsWith(string text, string value)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        return value.Length <= text.Length && Match(text, value, 0);
    }

    internal static bool EndsWith(string text, string value)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        return value.Length <= text.Length && Match(text, value, text.Length - value.Length);
    }

    internal static int IndexOf(string text, char value) => IndexOf(text, value, 0, text.Length);

    internal static int IndexOf(string text, char value, int startIndex) =>
        IndexOf(text, value, startIndex, text.Length - startIndex);

    internal static int IndexOf(string text, char value, int startIndex, int count)
    {
        Range(text, startIndex, count);
        int end = startIndex + count;
        for (int i = startIndex; i < end; i++)
            if (text[i] == value)
                return i;
        return -1;
    }

    internal static int IndexOf(string text, string value) => IndexOf(text, value, 0, text.Length);

    internal static int IndexOf(string text, string value, int startIndex) =>
        IndexOf(text, value, startIndex, text.Length - startIndex);

    internal static int IndexOf(string text, string value, int startIndex, int count)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        Range(text, startIndex, count);
        int end = startIndex + count - value.Length;
        for (int i = startIndex; i <= end; i++)
            if (Match(text, value, i))
                return i;
        return -1;
    }

    internal static int IndexOfAny(string text, char[] anyOf) => IndexOfAny(text, anyOf, 0, text.Length);

    internal static int IndexOfAny(string text, char[] anyOf, int startIndex) =>
        IndexOfAny(text, anyOf, startIndex, text.Length - startIndex);

    internal static int IndexOfAny(string text, char[] anyOf, int startIndex, int count)
    {
        if (anyOf == null)
            throw new ArgumentNullException(nameof(anyOf));
        Range(text, startIndex, count);
        int end = startIndex + count;
        for (int i = startIndex; i < end; i++)
        for (int j = 0; j < anyOf.Length; j++)
            if (text[i] == anyOf[j])
                return i;
        return -1;
    }

    internal static bool Contains(string text, string value) => IndexOf(text, value) >= 0;

    internal static bool Contains(string text, char value) => IndexOf(text, value) >= 0;

    internal static string Replace(string text, char oldChar, char newChar)
    {
        if (oldChar == newChar || IndexOf(text, oldChar) < 0)
            return text;
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (chars[i] == oldChar)
                chars[i] = newChar;
        return new string(chars);
    }

    internal static string Replace(string text, string oldValue, string newValue)
    {
        if (oldValue == null)
            throw new ArgumentNullException(nameof(oldValue));
        if (oldValue.Length == 0)
            throw new ArgumentException("Empty search string.", nameof(oldValue));
        if (newValue == null)
            newValue = string.Empty;
        int hits = 0,
            position = 0;
        while (position <= text.Length - oldValue.Length)
        {
            int next = IndexOf(text, oldValue, position, text.Length - position);
            if (next < 0)
                break;
            hits++;
            position = next + oldValue.Length;
        }
        if (hits == 0 || oldValue == newValue)
            return text;
        long length = (long)text.Length + (long)hits * (newValue.Length - oldValue.Length);
        if (length > int.MaxValue)
            throw new OutOfMemoryException();
        var result = new char[(int)length];
        int source = 0,
            dest = 0;
        while (source < text.Length)
        {
            if (source <= text.Length - oldValue.Length && Match(text, oldValue, source))
            {
                for (int i = 0; i < newValue.Length; i++)
                    result[dest++] = newValue[i];
                source += oldValue.Length;
            }
            else
                result[dest++] = text[source++];
        }
        return new string(result);
    }
}
