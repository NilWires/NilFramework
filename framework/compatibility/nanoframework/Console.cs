namespace System;
/// <summary>Device text output: the board's console where there is one, otherwise the DebugLog capture.</summary>
public static class Console
{
    public static void Write(string? value) => NilFramework.Diagnostics.DebugLog.Append(value);
    public static void Write(object? value) => NilFramework.Diagnostics.DebugLog.Append(value?.ToString());
    public static void Write(int value) => Write(value.ToString());
    public static void WriteLine() => NilFramework.Diagnostics.DebugLog.Append("\r\n");
    public static void WriteLine(string? value) { Write(value); WriteLine(); }
    public static void WriteLine(object? value) { Write(value); WriteLine(); }
    public static void WriteLine(int value) { Write(value); WriteLine(); }
}
