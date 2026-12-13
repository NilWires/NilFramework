using System;
using System.Device.Gpio;
using System.Runtime.InteropServices;
namespace NilFramework.OptimizationTests;
public struct Pure { public int Value; }
public sealed class Holder { public Pure Data; }
public sealed class Survivor {
    public int Value;
    public int Observe() { Cases.Collect(); return Value; }
}
public static class Cases
{
    [DllImport("nilframework",EntryPoint="opt_collect",CallingConvention=CallingConvention.Cdecl)] public static extern int Collect();
    [DllImport("nilframework",EntryPoint="opt_fail_write",CallingConvention=CallingConvention.Cdecl)] private static extern void FailWrite(int value);
    [DllImport("nilframework",EntryPoint="native_bytes",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeBytes(byte[] data,int length);
    [DllImport("nilframework",EntryPoint="native_raise",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeRaise(int value);
    private static Survivor Make(int value) => new Survivor { Value=value };
    private static Holder MakeHolder(int value) => new Holder { Data=new Pure { Value=value } };
    private static int ObserveRef(ref Pure data) { Collect(); return data.Value; }
    private static int Forward(byte[] data,int length) { Collect(); return NativeBytes(data,length); }
    private static void RaiseBeforeStore(Survivor value) { NativeRaise(0); value.Value=99; }
    public static int Main(int seed)
    {
        Collect(); // Observable native side effect: a pending native entry must skip it.
        int checks=0;
        if(Make(seed).Observe()==seed) checks|=1;
        if(ObserveRef(ref MakeHolder(seed).Data)==seed) checks|=2;
        if(Forward(new byte[]{1,2,3},3)==6) checks|=4;
        using var controller=new GpioController();
        using var pin=controller.OpenPin(2,PinMode.Output);
        pin.Write((PinValue)seed);
        if((int)pin.Read()!=(seed==0 ? 0 : 1)) return -1;
        pin.Dispose();
        try { pin.Write(true); }
        catch(InvalidOperationException e) { if(e.Message=="GPIO pin is disposed.") checks|=8; }
        GpioPin? missing=null;
        try { missing!.Write(true); }
        catch(NullReferenceException) { checks|=16; }
        using var valid=controller.OpenPin(3,PinMode.Output);
        FailWrite(1);
        try { valid.Write(true); }
        catch(InvalidOperationException e) { if(e.Message=="GPIO adapter failed.") checks|=32; }
        finally { FailWrite(0); }
        try { controller.OpenPin(-1,PinMode.Output); }
        catch(ArgumentOutOfRangeException) { checks|=64; }
        var unchanged=Make(seed);
        try { RaiseBeforeStore(unchanged); }
        catch(InvalidOperationException) { if(unchanged.Value==seed) checks|=128; }
        return checks;
    }
}
