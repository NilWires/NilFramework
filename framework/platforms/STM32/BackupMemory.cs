using System;
using System.Runtime.InteropServices;

namespace nanoFramework.Hardware.Stm32;

public static class BackupMemory
{
    private static int Check(int status)
    {
        if (status == -6)
            throw new NotSupportedException("STM32 backup-register provider is not installed.");
        if (status < 0)
            throw new InvalidOperationException("STM32 backup-register operation failed.");
        return status;
    }

    public static int Size => Check(NativeSize());

    private static void Range(uint position, int length)
    {
        int size = Size;
        if (length < 0 || (ulong)position + (uint)length > (uint)size)
            throw new ArgumentOutOfRangeException(nameof(position));
    }

    public static void ReadBytes(uint position, byte[] value)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        Range(position, value.Length);
        Check(Read(position, value, value.Length));
    }

    public static void WriteBytes(uint position, byte[] value)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        Range(position, value.Length);
        Check(Write(position, value, value.Length));
    }

    private static ulong ReadNumber(uint position, int size)
    {
        var bytes = new byte[size];
        ReadBytes(position, bytes);
        ulong value = 0;
        for (int i = 0; i < size; i++)
            value |= (ulong)bytes[i] << (8 * i);
        return value;
    }

    private static void WriteNumber(uint position, ulong value, int size)
    {
        var bytes = new byte[size];
        for (int i = 0; i < size; i++)
            bytes[i] = (byte)(value >> (8 * i));
        WriteBytes(position, bytes);
    }

    public static bool ReadBoolean(uint position) => ReadNumber(position, 1) != 0;

    public static byte ReadByte(uint position) => (byte)ReadNumber(position, 1);

    public static short ReadInt16(uint position) => unchecked((short)ReadNumber(position, 2));

    public static int ReadInt32(uint position) => unchecked((int)ReadNumber(position, 4));

    public static long ReadInt64(uint position) => unchecked((long)ReadNumber(position, 8));

    public static ushort ReadUInt16(uint position) => (ushort)ReadNumber(position, 2);

    public static uint ReadUInt32(uint position) => (uint)ReadNumber(position, 4);

    public static ulong ReadUInt64(uint position) => ReadNumber(position, 8);

    public static float ReadSingle(uint position) => BitConverter.Int32BitsToSingle(ReadInt32(position));

    public static DateTime ReadDateTime(uint position) => new DateTime(ReadInt64(position));

    public static TimeSpan ReadTimeSpan(uint position) => new TimeSpan(ReadInt64(position));

    public static string ReadString(uint position, uint lenght)
    {
        if (lenght > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(lenght));
        Range(position, (int)lenght);
        var bytes = new byte[(int)lenght];
        ReadBytes(position, bytes);
        var chars = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
            chars[i] = (char)bytes[i];
        return new string(chars);
    }

    public static void WriteBoolean(uint position, bool value) => WriteNumber(position, value ? 1UL : 0UL, 1);

    public static void WriteByte(uint position, byte value) => WriteNumber(position, value, 1);

    public static void WriteInt16(uint position, short value) => WriteNumber(position, unchecked((ulong)value), 2);

    public static void WriteInt32(uint position, int value) => WriteNumber(position, unchecked((ulong)value), 4);

    public static void WriteInt64(uint position, long value) => WriteNumber(position, unchecked((ulong)value), 8);

    public static void WriteUInt16(uint position, ushort value) => WriteNumber(position, value, 2);

    public static void WriteUInt32(uint position, uint value) => WriteNumber(position, value, 4);

    public static void WriteUInt64(uint position, ulong value) => WriteNumber(position, value, 8);

    public static void WriteSingle(uint position, float value) =>
        WriteInt32(position, BitConverter.SingleToInt32Bits(value));

    public static void WriteDateTime(uint position, DateTime value) => WriteInt64(position, value.Ticks);

    public static void WriteTimeSpan(uint position, TimeSpan value) => WriteInt64(position, value.Ticks);

    public static void WriteString(uint position, string value)
    {
        if (value == null)
            throw new ArgumentNullException(nameof(value));
        Range(position, value.Length);
        var bytes = new byte[value.Length];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = unchecked((byte)value[i]);
        WriteBytes(position, bytes);
    }

    [DllImport("nilframework", EntryPoint = "hex_stm32_backup_size", CallingConvention = CallingConvention.Cdecl)]
    static extern int NativeSize();

    [DllImport("nilframework", EntryPoint = "hex_stm32_backup_read", CallingConvention = CallingConvention.Cdecl)]
    static extern int Read(uint position, byte[] bytes, int length);

    [DllImport("nilframework", EntryPoint = "hex_stm32_backup_write", CallingConvention = CallingConvention.Cdecl)]
    static extern int Write(uint position, byte[] bytes, int length);
}
