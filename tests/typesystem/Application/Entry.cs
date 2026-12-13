namespace NilFramework.Tests.TypeSystem;

public static class Entry
{
    public static int Run()
    {
        var cell = new Cell<int>(); ICell<int> view = cell; view.Write(19);
        int checks = view.Read() == 19 ? 1 : 0;
        Base<int> parent = cell; if (parent.Kind() == 2) checks |= 2;
        if (cell.Transform(21) == 21 && cell.Transform(9000000000L) == 9000000001L) checks |= 4;
        if (cell.Choose<string>(17, "chosen") == "chosen") checks |= 8;
        var nested = new Outer<int>.Inner<string> { First = 7, Second = "seven" };
        if (nested.Pick<long>(12345678901L) == 12345678901L && nested.First == 7 && nested.Second == "seven") checks |= 16;
        var pair = GenericCaller<int>.Make<string>(23, "pair");
        if (pair.First == 23 && pair.Second == "pair") checks |= 32;
        int value = 41; if (Functions.Read<int>(ref value) == 41 && Functions.Identity<long>(9000000000L) == 9000000000L) checks |= 64;
        var array = new Pair<int, long>[1]; array[0] = new Pair<int, long> { First = 2, Second = 3 };
        if (array[0].First + array[0].Second == 5 && ClosedOverloads() == 124 && ClosedArrayOverloads() == 2 && ClosedMethodOverloads() == "selected") checks |= 128;
        return checks;
    }

    // These two host-only probes remain outside the firmware target profile.
    public static int? Nullable(int? value) => Functions.Identity<int?>(value);
    public static int[,] Rectangular(int[,] value) => Functions.Identity<int[,]>(value);
    public static int ClosedOverloads()
    {
        // T=long makes Transform(T) and Transform(long) look identical after
        // substitution. Binding must preserve the original declaration identity.
        var value = new Base<long>();
        return Functions.Transform<long>(value, 123L) == 123L ? (int)value.Transform(123L) : -1;
    }
    public static int ClosedArrayOverloads()
    {
        var value = new Base<long>(); var array = new long[1];
        return Functions.Array<long>(value, array) == 1 ? value.Array(array) : -1;
    }
    public static string ClosedMethodOverloads()
    {
        var value = new Base<long>();
        return Functions.Map<long, string>(value, 123L, "ignored") == null ? value.Map<string>(123L, "selected") : "wrong";
    }
}
