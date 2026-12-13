using System;
using System.Diagnostics;

namespace NilFramework.Diagnostics
{
    /// <summary>
    /// Text written with Console and Debug. On a board that has a console the text goes there
    /// at once; elsewhere it is kept in a bounded buffer that a transport must drain explicitly.
    /// </summary>
    public static class DebugLog
    {
#if NILFRAMEWORK_BOARD_CONSOLE
        // The board's serial console; the firmware build of a board that has one turns this on.
        // A negative result means the write was refused: the text is kept instead.
        [System.Runtime.InteropServices.DllImport("nilframework", EntryPoint = "hex_console_write", CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
        private static extern int ConsoleWrite(byte[] text, int count);
        private static bool ToConsole(string value)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value);
            return ConsoleWrite(bytes, bytes.Length) >= 0;
        }
#endif
        public const int Capacity = 512;
        private static char[]? buffer;
        private static int head, count, dropped;
        public static int PendingCharacters => count;
        public static int DroppedCharacters => dropped;

        internal static void Append(string? value)
        {
            if (value == null || value.Length == 0) return;
#if NILFRAMEWORK_BOARD_CONSOLE
            if (ToConsole(value)) return;
#endif
            for (int i = 0; i < value.Length; i++) Store(value[i]);
        }
        internal static void Append(char value)
        {
#if NILFRAMEWORK_BOARD_CONSOLE
            if (ToConsole(value.ToString())) return;
#endif
            Store(value);
        }
        private static void Store(char value)
        {
            if (count == Capacity) { if (dropped < int.MaxValue) dropped++; return; }
            if (buffer == null) buffer = new char[Capacity];
            buffer[(head + count) % Capacity] = value;
            count++;
        }
        public static int Read(char[] destination, int offset, int length)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (offset < 0 || length < 0 || offset > destination.Length - length)
                throw new ArgumentOutOfRangeException();
            int taken = count < length ? count : length;
            for (int i = 0; i < taken; i++) destination[offset + i] = buffer![(head + i) % Capacity];
            head = (head + taken) % Capacity; count -= taken;
            return taken;
        }
        public static void Clear() { head = count = dropped = 0; }
    }
}

namespace System.Diagnostics
{
    /// <summary>DEBUG-only writes to the bounded NilFramework diagnostic capture.</summary>
    public static class Debug
    {
        [Conditional("DEBUG")] public static void Assert(bool condition) => Assert(condition, null, null);
        [Conditional("DEBUG")] public static void Assert(bool condition, string? message) => Assert(condition, message, null);
        [Conditional("DEBUG")] public static void Assert(bool condition, string? message, string? detailMessage)
        {
            if (condition) return;
            NilFramework.Diagnostics.DebugLog.Append("Assertion failed: ");
            NilFramework.Diagnostics.DebugLog.Append(message);
            if (detailMessage != null) { NilFramework.Diagnostics.DebugLog.Append(' '); NilFramework.Diagnostics.DebugLog.Append(detailMessage); }
            NilFramework.Diagnostics.DebugLog.Append('\r'); NilFramework.Diagnostics.DebugLog.Append('\n');
        }
        [Conditional("DEBUG")] public static void Write(string? message) => NilFramework.Diagnostics.DebugLog.Append(message);
        [Conditional("DEBUG")] public static void Write(object? value) => NilFramework.Diagnostics.DebugLog.Append(value?.ToString());
        [Conditional("DEBUG")] public static void WriteLine(string? message)
        { NilFramework.Diagnostics.DebugLog.Append(message); NilFramework.Diagnostics.DebugLog.Append('\r'); NilFramework.Diagnostics.DebugLog.Append('\n'); }
        [Conditional("DEBUG")] public static void WriteLine(object? value)
        { NilFramework.Diagnostics.DebugLog.Append(value?.ToString()); NilFramework.Diagnostics.DebugLog.Append('\r'); NilFramework.Diagnostics.DebugLog.Append('\n'); }
        [Conditional("DEBUG")] public static void WriteLine() { NilFramework.Diagnostics.DebugLog.Append('\r'); NilFramework.Diagnostics.DebugLog.Append('\n'); }
    }
}
