using System;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
namespace NilFramework.Debugging;
public delegate void UsbCallback(int value);
public struct UsbPosition { public int X; public long Y; }
public sealed class UsbReceiver
{
    public int Total;
    public void Add(int value) { Total+=value; }
}
public static class UsbViews
{
    [DllImport("nilframework",EntryPoint="hex_debug_views_barrier",CallingConvention=CallingConvention.Cdecl)]
    private static extern int Barrier(int value);
    public static int Entry()
    {
        var first=new UsbReceiver();
        var second=new UsbReceiver();
        UsbCallback callback=first.Add;
        callback+=second.Add;
        var inner=new InvalidOperationException("inner USB error");
        var error=new ArgumentException("outer USB error", "sensor", inner);
        int[] samples=new int[]{7,5};
        ref int alias=ref Select(samples);
        alias=15;
        var points=new UsbPosition[2];
        ref UsbPosition pointAlias=ref SelectPoint(points);
        pointAlias.X=7;pointAlias.Y=1234567890123L;
        int result=Barrier(alias); // BREAK_USB_VIEWS
        callback(result); // BREAK_USB_RETURN
        return first.Total==16 && second.Total==16 && alias==15 && error.InnerException==inner && pointAlias.X==7 && pointAlias.Y==1234567890123L ? 255 : 0;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref int Select(int[] values) { return ref values[1]; }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref UsbPosition SelectPoint(UsbPosition[] values) { return ref values[1]; }
}
