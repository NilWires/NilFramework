using System.Device;
using System.Device.Gpio;
using System.Device.Spi;
using System.Runtime.InteropServices;
using NilFramework.Devices;

namespace NilFramework.Samples.SpiDmaRecovery;
public static class Program
{
    private const int Length=1025;
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_recovery_probe")] private static extern void Probe(int phase);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_bench_start")] private static extern uint Start();
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_bench_stop")] private static extern uint Stop(uint start);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_bench_compute_clang")] private static extern uint ComputeClang(uint seed,int count);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_bench_compute_gcc")] private static extern uint ComputeGcc(uint seed,int count);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_bench_gpio_clang")] private static extern int GpioClang(int count);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_bench_gpio_gcc")] private static extern int GpioGcc(int count);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_bench_gpio_sdk")] private static extern int GpioSdk(int count);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_gpio_write")] private static extern int NativeWrite(int pin,int value);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="hex_bench_report")] private static extern void Report(int kind,int count,uint cycles,uint value);

    private static uint Compute(uint x,int count)
    {
        for(int i=0;i<count;i++) { x^=x<<13; x^=x>>17; x^=x<<5; }
        return x;
    }
    private static int Benchmark(int seed)
    {
        const int loops=200_000,writes=10_000;
        uint start=Start(); uint expected=Compute((uint)seed,loops); uint cycles=Stop(start);
        Report(0,loops,cycles,expected);
        start=Start(); uint clang=ComputeClang((uint)seed,loops); cycles=Stop(start);
        Report(1,loops,cycles,clang);
        start=Start(); uint gcc=ComputeGcc((uint)seed,loops); cycles=Stop(start);
        Report(2,loops,cycles,gcc);
        if(clang!=expected || gcc!=expected) return -201;
        using var gpio=new GpioController();
        using var led=gpio.OpenPin(NilFramework.Hardware.Pins.GPIO25,PinMode.Output);
        start=Start();
        for(int i=0;i<writes;i++) led.Write((i&1)!=0);
        cycles=Stop(start); Report(3,writes,cycles,(uint)(int)led.Read());
        start=Start(); int result=GpioClang(writes); cycles=Stop(start);
        if(result!=0) return -202;
        Report(4,writes,cycles,(uint)(int)led.Read());
        start=Start(); result=GpioGcc(writes); cycles=Stop(start);
        if(result!=0) return -203;
        Report(5,writes,cycles,(uint)(int)led.Read());
        start=Start(); result=GpioSdk(writes); cycles=Stop(start);
        if(result!=0) return -204;
        Report(6,writes,cycles,(uint)(int)led.Read());
        start=Start();
        for(int i=0;i<writes;i++) if(NativeWrite(25,i&1)!=0) return -205;
        cycles=Stop(start); Report(7,writes,cycles,(uint)(int)led.Read());
        return 0;
    }
    private static int Transfer(SpiDevice spi,byte[] tx,byte[] rx,int seed)
    {
        for(int n=0;n<tx.Length;n++) { tx[n]=(byte)(n+seed); rx[n]=(byte)~tx[n]; }
        using var op=spi.BeginTransferFullDuplex(tx,rx);
        Probe(0);
        while(!op.Poll()) Probe(4);
        if(op.State!=DeviceOperationState.Completed || op.NativeResult!=0 || op.Transferred!=Length) return -21;
        for(int n=0;n<tx.Length;n++) if(tx[n]!=rx[n]) return -22;
        Probe(12);
        return 0;
    }
    public static int Main(int iteration)
    {
        if((iteration&15)==0) { int bench=Benchmark(iteration+1); if(bench!=0) return bench; }
        using var spi=SpiDevice.Create(new SpiConnectionSettings(0,-1) {
            ClockFrequency=1_000_000,Mode=SpiMode.Mode0,DataBitLength=8 });
        var tx=new byte[Length]; var rx=new byte[Length];
        using(var cancelled=spi.BeginTransferFullDuplex(tx,rx)) {
            Probe(0);
            cancelled.Cancel(); cancelled.Cancel(); // Idempotent terminal cancel.
            if(cancelled.State!=DeviceOperationState.Cancelled || cancelled.NativeResult!=-10) return -11;
            Probe(10);
            cancelled.Dispose(); cancelled.Dispose();
        }
        Probe(2);
        int result=Transfer(spi,tx,rx,iteration*3); if(result!=0) return result;
        Probe(2);
        using(var timeout=spi.BeginTransferFullDuplex(tx,rx)) {
            Probe(0);
            // Real cooperative request deadline is 100ms; deliberately miss it.
            DelayHelper.DelayMicroseconds(120_000,true);
            if(!timeout.Poll() || timeout.State!=DeviceOperationState.Failed || timeout.NativeResult!=-7) return -12;
            Probe(11);
        }
        Probe(2);
        result=Transfer(spi,tx,rx,iteration*3+1); if(result!=0) return result;
        Probe(2);
        using(var abandoned=spi.BeginTransferFullDuplex(tx,rx)) {
            Probe(0);
            abandoned.Dispose(); abandoned.Dispose(); // Dispose must cancel Pending.
            Probe(13);
        }
        Probe(2);
        result=Transfer(spi,tx,rx,iteration*3+2); if(result!=0) return result;
        Probe(2);
        return 0;
    }
}
