namespace NilFramework.Samples;

public sealed class SequenceHolder
{
    public HeapNode?[]? Nodes;
    public string? Name;
}

public static class SequenceCases
{
    public static int CovariantStore(int a,int b)
    {
        object[] view=new HeapNode[1];
        try {view[0]="wrong element type";}
        catch(System.SystemException exception) {return exception.Message=="Attempted to access an element as a type incompatible with the array." ? a+b+1 : -1;}
        return -2;
    }
    public static int InitializedArrays(int a, int b)
    {
        int[] numbers = new int[] { 1, -2, int.MaxValue, 0x12345678 };
        char[] chars = new char[] { '\0', 'ż', '\ud800', '\udfff' };
        byte[] bytes = new byte[] { 0, 1, 128, 255, 77 };
        int sum = a + b;
        for (int i = 0; i < numbers.Length; ++i) sum += numbers[i];
        for (int i = 0; i < chars.Length; ++i) sum += chars[i];
        for (int i = 0; i < bytes.Length; ++i) sum += bytes[i];
        return sum;
    }
    public static int IntArray(int a, int b)
    {
        var values = new int[(b & 15) + 1];
        int sum = 0;
        for (int i = 0; i < values.Length; ++i) { sum += values[i]; values[i] = a + i; }
        for (int i = 0; i < values.Length; ++i) sum += values[i];
        return sum + values.Length;
    }
    public static int SmallArrays(int a, int b)
    {
        int n = (b & 7) + 1;
        var bytes = new byte[n]; var chars = new char[n]; var flags = new bool[n];
        for (int i = 0; i < n; ++i) { bytes[i] = (byte)(a + i); chars[i] = (char)(a - i); flags[i] = i < (b & 7); }
        int sum = 0;
        for (int i = 0; i < n; ++i) sum += bytes[i] + chars[i] + (flags[i] ? 1 : 0);
        return sum;
    }
    public static int ReferenceArray(int a, int b)
    {
        var holder = new SequenceHolder();
        holder.Nodes = new HeapNode?[4]; holder.Name = "roots";
        for (int i = 0; i < 4; ++i) holder.Nodes[i] = new HeapNode(a + i, null);
        _ = new HeapNode(b, null);
        int sum = holder.Name.Length;
        for (int i = 0; i < holder.Nodes.Length; ++i) sum += holder.Nodes[i]!.Value;
        return sum;
    }
    public static int JaggedArray(int a, int b)
    {
        var values = new int[3][];
        for (int i = 0; i < 3; ++i) { values[i] = new int[i + 1]; values[i][i] = a + b + i; }
        int sum = 0;
        for (int i = 0; i < values.Length; ++i) sum += values[i][i] + values[i].Length;
        return sum;
    }
    public static int ArrayCycle(int a, int b)
    {
        var cycle = new object[1]; cycle[0] = cycle;
        object[] mixed = new object[] { new object(), "text", cycle };
        _ = new HeapNode(a, null);
        return (cycle[0] == cycle && mixed[0] != mixed[1] && mixed[2] == cycle ? a : b) + cycle.Length;
    }
    private static char[] MakeArray(int length) => new char[(length & 7) + 1];
    private static int TakeArrays(char[] a, char[] b) => a.Length + b.Length;
    public static int ArrayArguments(int a, int b) => TakeArrays(MakeArray(a), MakeArray(b)) + new string(MakeArray(a)).Length + new string(MakeArray(b)).Length;
    public static int Utf16Literal(int a, int b)
    {
        string s = "A\0ż\uD83D\uDE80\uD800";
        int sum = s.Length + string.Empty.Length;
        for (int i = 0; i < s.Length; ++i) sum += s[i];
        return (object)s == (object)"A\0ż\uD83D\uDE80\uD800" ? sum + a + b : -1;
    }
    public static int StringRepeat(int a, int b)
    {
        string s = new string((char)a, b & 7);
        int sum = s.Length;
        for (int i = 0; i < s.Length; ++i) sum += s[i];
        return sum + (string.IsNullOrEmpty(s) ? 10 : 20);
    }
    public static int StringFromArray(int a, int b)
    {
        var chars = MakeArray(b);
        for (int i = 0; i < chars.Length; ++i) chars[i] = (char)(a + i);
        string s = new string(chars);
        chars[0] = (char)(a + 77);
        return s.Length + s[0] + s[s.Length - 1];
    }
    private static string MakeText(int a, int b) => new string((char)a, (b & 3) + 1);
    public static int StringConcat(int a, int b)
    {
        string s = MakeText(a, b) + "|" + MakeText(b, a);
        string t = string.Concat(null, s, string.Empty, "!");
        int sum = t.Length;
        for (int i = 0; i < t.Length; ++i) sum += t[i];
        return sum;
    }
    public static int StringSlice(int a, int b)
    {
        string s = "012345🚀" + MakeText(a, b);
        string t = s.Substring(2, 4) + s.Substring(6);
        int sum = t.Length;
        for (int i = 0; i < t.Length; ++i) sum += t[i];
        return sum + ((object)s.Substring(0, s.Length) == (object)s ? 1 : 0) + MakeText(a, b).Substring(0, 1)[0];
    }
    public static int StringEquality(int a, int b)
    {
        string x = MakeText(a, b), y = MakeText(a, b), z = MakeText(b, a);
        return (Equal(x, y) ? 1 : 0) + (x != z ? 2 : 0) + (string.Equals(x, y) ? 4 : 0) +
            (x.Equals(y) ? 8 : 0) + (string.IsNullOrEmpty(null) ? 16 : 0) +
            (string.Concat(null, string.Empty) == "" ? 32 : 0);
    }
    private static bool Equal(string x, string y) => x == y;
    public static int StringArray(int a, int b)
    {
        var strings = new string[3];
        strings[0] = MakeText(a, b); strings[1] = MakeText(b, a); strings[2] = strings[0] + strings[1];
        return strings[0].Length + strings[1].Length + strings[2].Length + strings[2][0];
    }
    public static int StringIdentity(int a, int b)
    {
        string x = MakeText(a, b), y = MakeText(a, b), empty = string.Empty;
        return ((object)x != (object)y ? 1 : 0) +
            ((object)string.Concat(x, empty) == (object)x ? 2 : 0) +
            ((object)string.Concat(empty, x, empty) == (object)x ? 4 : 0) +
            ((object)string.Concat(empty, empty, x, empty) == (object)x ? 8 : 0) +
            ((object)new string(new char[0]) == (object)empty ? 16 : 0) +
            ((object)new string((char)a, 0) == (object)empty ? 32 : 0);
    }
    public static int CharRoundtrip(int a, int b)
    {
        string original = "x\0🚀y" + MakeText(a, b);
        char[] chars = original.ToCharArray();
        char[] part = original.ToCharArray(1, 3);
        chars[0] = (char)b;
        string rebuilt = new string(chars, 1, chars.Length - 1);
        int sum = original[0] + rebuilt.Length + part.Length + MakeText(a, b).ToCharArray()[0];
        foreach (char ch in rebuilt) sum += ch;
        foreach (char ch in part) sum += ch;
        return sum;
    }
}

public static class SequenceFaults
{
    public static int ArrayNegative(int a, int b) => new int[-1 + (a & 0)].Length + b;
    public static int ArrayBounds(int a, int b) { var x = new int[1]; return x[a - a - 1] + a + b; }
    public static int ArrayUpper(int a, int b) { var x = new int[0]; x[0] = a; return b; }
    public static int StringBounds(int a, int b) { var s = new string('a', 1); return s[1] + a + b; }
    public static int StringNull(int a, int b) { string? s = null; return s!.Length + a + b; }
    public static int SubstringBounds(int a, int b) => "abc".Substring(2, int.MaxValue).Length + a + b;
    public static int ArrayHuge(int a, int b) => new int[int.MaxValue].Length + a + b;
    public static int StringHuge(int a, int b) => new string((char)a, int.MaxValue).Length + b;
    public static int CharSliceBounds(int a, int b) => "abc".ToCharArray(1, int.MaxValue).Length + a + b;
}

public static class SequenceRejected
{
    private static int Store(object[] array) { array[0] = "wrong element type"; return array.Length; }
    public static int Covariance(int a, int b) => Store(new HeapNode[1]) + a + b;
    public static int StructArray(int a, int b) => new UnsupportedValue[1].Length + a + b;
}
public struct UnsupportedValue { public int First; public int Second; }
