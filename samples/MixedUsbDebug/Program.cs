using System.Runtime.InteropServices;
namespace NilFramework.Samples.MixedUsbDebug;
public static class Program
{
    [DllImport("nilframework", EntryPoint="hex_gpio_count", CallingConvention=CallingConvention.Cdecl)]
    private static extern int GpioCount();
    [DllImport("nilframework", EntryPoint="hex_mixed_transform", CallingConvention=CallingConvention.Cdecl)]
    private static extern int Transform(int left, int right);
    public static int Main()
    {
        int pins = GpioCount(); // BREAK_ADAPTER_CALL: C# -> real native adapter -> C#
        int left = 7;
        int right = 5;
        int result = Transform(left, right); // BREAK_NATIVE_CALL
        int final = result + 1; // BREAK_MANAGED_RETURN
        return pins > 0 && final == 25 ? 255 : 0; // BREAK_RESULT
    }
}
