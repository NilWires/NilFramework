using System;
using System.Diagnostics;
using NilFramework.Diagnostics;

namespace DebugLogTests;
public static class Cases
{
    static int calls;
    static string Message() { calls++; return "abc"; }
    public static int Run()
    {
        if (Builder() != 255) return 20;
        DebugLog.Clear(); calls = 0;
        Debug.Assert(true, "ignored");
        Debug.Assert(false, Message(), "detail");
        char[] assertion = new char[64];
#if DEBUG
        int asserted=DebugLog.Read(assertion,0,assertion.Length);
        if(calls!=1 || new string(assertion,0,asserted)!="Assertion failed: abc detail\r\n")return 21;
#else
        if(calls!=0 || DebugLog.PendingCharacters!=0)return 22;
#endif
        DebugLog.Clear(); calls=0;
        Debug.WriteLine(Message());
        char[] text = new char[520];
#if DEBUG
        if (calls != 1 || DebugLog.Read(text, 1, 520 - 1) != 5 || text[1] != 'a' || text[4] != '\r' || text[5] != '\n') return 1;
        Debug.Write((string)null); Debug.Write((object)null);
        if (DebugLog.PendingCharacters != 0) return 2;
        for (int i = 0; i < 520; i++) Debug.Write("x");
        if (DebugLog.PendingCharacters != 512 || DebugLog.DroppedCharacters != 8) return 3;
        System.GC.Collect();
        if (DebugLog.Read(text, 0, 500) != 500) return 4;
        for (int i = 0; i < 500; i++) if (text[i] != 'x') return 5;
        Debug.WriteLine((object)123);
        if (DebugLog.Read(text, 2, 510) != 17 || text[14] != '1' || text[16] != '3' || text[18] != '\n') return 6;
        if (DebugLog.PendingCharacters != 0 || DebugLog.DroppedCharacters != 8) return 7;
#else
        if (calls != 0 || DebugLog.PendingCharacters != 0 || DebugLog.DroppedCharacters != 0) return 8;
#endif
        int errors = 0;
        try { DebugLog.Read(null, 0, 0); } catch (ArgumentNullException) { errors++; }
        try { DebugLog.Read(text, int.MaxValue, 1); } catch (ArgumentOutOfRangeException) { errors++; }
        try { DebugLog.Read(text, 0, -1); } catch (ArgumentOutOfRangeException) { errors++; }
        if (errors != 3) return 9;
        DebugLog.Clear();
        return DebugLog.DroppedCharacters == 0 && DebugLog.PendingCharacters == 0 ? 255 : 10;
    }
    static int Builder()
    {
        string[] parts = new string[] { "a", null, "", "b", "λ", "c", "d" };
        if (string.Concat(parts) != "abλcd" || string.Concat(new string[0]) != "" || string.Concat(new string[] { null, null }) != "") return 8;
        bool nullFailed = false;
        try { string.Concat((string[])null); } catch (ArgumentNullException) { nullFailed = true; }
        if (!nullFailed) return 9;
        string large = new string('z', 1600);
        bool exhausted = false;
        try { string.Concat(new string[] { large, large }); } catch (OutOfMemoryException) { exhausted = true; }
        System.GC.Collect();
        if (!exhausted || string.Concat(parts) != "abλcd") return 10;
        var builder = new System.Text.StringBuilder(1, 64);
        builder.Append("abc").Append(123).AppendLine().Append((string)null);
        System.GC.Collect();
        if (builder.ToString() != "abc123\r\n" || builder.ToString(1, 3) != "bc1") return 1;
        builder.Length = 3; builder.Length = 5;
        if (builder[3] != '\0' || builder[4] != '\0') return 2;
        builder[0] = 'z';
        if (builder.ToString(0, 3) != "zbc") return 3;
        int errors = 0;
        try { builder.Append(new string('x', 64)); } catch (ArgumentOutOfRangeException) { errors++; }
        if (builder.Length != 5) return 4;
        try { builder.Capacity = 4; } catch (ArgumentOutOfRangeException) { errors++; }
        try { builder.Length = -1; } catch (ArgumentOutOfRangeException) { errors++; }
        try { builder.ToString(int.MaxValue, 1); } catch (ArgumentOutOfRangeException) { errors++; }
        if (errors != 4 || builder.MaxCapacity != 64) return 5;
        builder.Clear(); builder.Capacity = 0; builder.Append("ok");
        DebugLog.Clear(); Console.Write("v="); Console.WriteLine(12);
        char[] captured = new char[6];
        if (DebugLog.Read(captured, 0, 6) != 6 || new string(captured) != "v=12\r\n") return 6;
        return builder.ToString() == "ok" ? 255 : 7;
    }
}
