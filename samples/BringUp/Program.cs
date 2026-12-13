using System.Runtime.InteropServices;

namespace NilFramework.Samples;

public static class BringUp
{
    [DllImport("nilframework", EntryPoint = "board_transform", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Transform(int value);

    [DllImport("nilframework", EntryPoint = "board_report", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Report(int value);

    public static int Checksum(int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
            sum += i;
        return sum;
    }

    public static int Main()
    {
        int sum = Checksum(50);
        int result = Transform(sum);
        Report(result);
        return result; // Expected: 3682.
    }
}

// Pure C# cases also run under .NET to provide an independent executable oracle.
public static class Cases
{
    public static int Arithmetic(int a, int b) => unchecked((a + b) * (a - 7) ^ ~b);
    public static int Branch(int a, int b)
    {
        if (a > b) return a - b;
        if (a == b) return -a;
        return a + b;
    }
    public static int Shifts(int a, int b) => (a << b) ^ (a >> b);
    public static int UnsignedShift(int a, int b) => (int)((uint)a >> b);
    public static int UnsignedCompare(int a, int b) => (uint)a < (uint)b ? 11 : 29;
    public static int Calls(int a, int b) => Arithmetic(a, b) + Branch(b, a);
    public static int Loop(int a, int b)
    {
        int result = b;
        for (int i = 0; i < (a & 31); i++) result = unchecked(result * 3 + i);
        return result;
    }
    public static int Negate(int a, int b) => -a + b;
    public static int Constants(int a, int b) => unchecked(a + int.MinValue + 127 + 128 - 1 + b);
    public static int Checked(int a, int b) => checked(a + b);
    public static long Wide(int a, int b) => (long)a + b;
    public static int Array(int a, int b) => (new int[a])[b];
    public static int Exception(int a, int b)
    {
        try { return checked(a + b); }
        catch (OverflowException) { return -1; }
    }
}
