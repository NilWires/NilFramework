using System;

namespace NilFramework.CompilerServices;

// Invariant decimal Integer profile: no NumberStyles/provider or hexadecimal overloads.
internal static class IntegerParse
{
    private static bool White(char c) => c == ' ' || c >= '\t' && c <= '\r';

    // 0 success, 1 malformed, 2 overflow. Scan the whole token before deciding
    // overflow, so a malformed suffix retains FormatException precedence.
    private static int Core(string? text, ulong positiveLimit, ulong negativeLimit, bool unsigned, out ulong bits)
    {
        bits = 0;
        if (text == null)
            return 1;
        int start = 0,
            end = text.Length;
        // Match the decimal parser's accepted trailing NUL terminators.
        while (end > 0 && text[end - 1] == '\0')
            end--;
        while (start < end && White(text[start]))
            start++;
        while (end > start && White(text[end - 1]))
            end--;
        if (start == end)
            return 1;
        bool negative = text[start] == '-';
        if (negative || text[start] == '+')
            start++;
        if (start == end)
            return 1;
        ulong limit = negative && !unsigned ? negativeLimit : positiveLimit;
        ulong magnitude = 0;
        bool overflow = false;
        for (int i = start; i < end; i++)
        {
            uint digit = unchecked((uint)(text[i] - '0'));
            if (digit > 9)
                return 1;
            if (magnitude > limit / 10 || magnitude == limit / 10 && digit > limit % 10)
                overflow = true;
            else if (!overflow)
                magnitude = magnitude * 10 + digit;
        }
        if (overflow || unsigned && negative && magnitude != 0)
            return 2;
        bits = negative ? unchecked(0UL - magnitude) : magnitude;
        return 0;
    }

    private static void Check(string? text, int status)
    {
        if (text == null)
            throw new ArgumentNullException("s");
        if (status == 1)
            throw new FormatException("Invalid invariant integer value.");
        if (status == 2)
            throw new OverflowException("Integer value is outside its range.");
    }

    public static byte ParseByte(string text)
    {
        int status = Core(text, 255UL, 0UL, true, out ulong bits);
        Check(text, status);
        return unchecked((byte)bits);
    }

    public static bool TryParseByte(string? text, out byte value)
    {
        int status = Core(text, 255UL, 0UL, true, out ulong bits);
        value = status == 0 ? unchecked((byte)bits) : (byte)0;
        return status == 0;
    }

    public static sbyte ParseSByte(string text)
    {
        int status = Core(text, 127UL, 128UL, false, out ulong bits);
        Check(text, status);
        return unchecked((sbyte)bits);
    }

    public static bool TryParseSByte(string? text, out sbyte value)
    {
        int status = Core(text, 127UL, 128UL, false, out ulong bits);
        value = status == 0 ? unchecked((sbyte)bits) : (sbyte)0;
        return status == 0;
    }

    public static short ParseInt16(string text)
    {
        int status = Core(text, 32767UL, 32768UL, false, out ulong bits);
        Check(text, status);
        return unchecked((short)bits);
    }

    public static bool TryParseInt16(string? text, out short value)
    {
        int status = Core(text, 32767UL, 32768UL, false, out ulong bits);
        value = status == 0 ? unchecked((short)bits) : (short)0;
        return status == 0;
    }

    public static ushort ParseUInt16(string text)
    {
        int status = Core(text, 65535UL, 0UL, true, out ulong bits);
        Check(text, status);
        return unchecked((ushort)bits);
    }

    public static bool TryParseUInt16(string? text, out ushort value)
    {
        int status = Core(text, 65535UL, 0UL, true, out ulong bits);
        value = status == 0 ? unchecked((ushort)bits) : (ushort)0;
        return status == 0;
    }

    public static int ParseInt32(string text)
    {
        int status = Core(text, 2147483647UL, 2147483648UL, false, out ulong bits);
        Check(text, status);
        return unchecked((int)bits);
    }

    public static bool TryParseInt32(string? text, out int value)
    {
        int status = Core(text, 2147483647UL, 2147483648UL, false, out ulong bits);
        value = status == 0 ? unchecked((int)bits) : (int)0;
        return status == 0;
    }

    public static uint ParseUInt32(string text)
    {
        int status = Core(text, 4294967295UL, 0UL, true, out ulong bits);
        Check(text, status);
        return unchecked((uint)bits);
    }

    public static bool TryParseUInt32(string? text, out uint value)
    {
        int status = Core(text, 4294967295UL, 0UL, true, out ulong bits);
        value = status == 0 ? unchecked((uint)bits) : (uint)0;
        return status == 0;
    }

    public static long ParseInt64(string text)
    {
        int status = Core(text, 9223372036854775807UL, 9223372036854775808UL, false, out ulong bits);
        Check(text, status);
        return unchecked((long)bits);
    }

    public static bool TryParseInt64(string? text, out long value)
    {
        int status = Core(text, 9223372036854775807UL, 9223372036854775808UL, false, out ulong bits);
        value = status == 0 ? unchecked((long)bits) : (long)0;
        return status == 0;
    }

    public static ulong ParseUInt64(string text)
    {
        int status = Core(text, 18446744073709551615UL, 0UL, true, out ulong bits);
        Check(text, status);
        return unchecked((ulong)bits);
    }

    public static bool TryParseUInt64(string? text, out ulong value)
    {
        int status = Core(text, 18446744073709551615UL, 0UL, true, out ulong bits);
        value = status == 0 ? unchecked((ulong)bits) : (ulong)0;
        return status == 0;
    }
}
