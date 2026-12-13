using System.Device.Gpio;
using System.Runtime.InteropServices;
namespace NilFramework.Samples;
public static class CompatibilityCases
{
    public static int GpioLifecycle(int a,int b)
    {
        using var controller = new GpioController();
        using var pin = controller.OpenPin(a&7,PinMode.Output);
        pin.Write(PinValue.High);
        int result = (int)pin.Read();
        pin.Toggle(); result += (int)pin.Read();
        try { controller.OpenPin(a&7); }
        catch (InvalidOperationException) { result += 10; }
        return result+b;
    }
    public static int GpioErrorCleanup(int a,int b)
    {
        int result=0;
        try { using var controller=new GpioController(); using var pin=controller.OpenPin(a&7,PinMode.Output); pin.Write(true); throw new Exception("test"); }
        catch (Exception) { result=100; }
        using var next=new GpioController(); using var again=next.OpenPin(a&7,PinMode.Output);
        return result+again.PinNumber+b;
    }
    [DllImport("nilframework",EntryPoint="native_bytes",CallingConvention=CallingConvention.Cdecl)]
    private static extern int NativeBytes(byte[] data,int count);
    public static int NativeBuffer(int a,int b)
    {
        var data = new byte[] { (byte)a,(byte)b,255 };
        int sum=NativeBytes(data,data.Length);
        return sum+data[0]+data[1]+data[2];
    }
}
