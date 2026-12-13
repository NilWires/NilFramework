using System.Device.Spi;
using System.Device.I2c;
using NilFramework.Devices;
namespace NilFramework.Samples;

// These examples require the RP2354 async bridge bound to the current HaContext.
public static class AsyncCases
{
    public static int SpiAsyncBytes(int a,int b)
    {
        using var device=SpiDevice.Create(new SpiConnectionSettings(0,a&7));
        var write=new byte[139]; var read=new byte[139]; read[0]=11; read[138]=22;
        for (int i=0;i<137;i++) write[i+1]=(byte)(a+b+i);
        using var pending=device.BeginTransferFullDuplex(new SpanByte(write,1,137),new SpanByte(read,1,137));
        int polls=0;
        while (!pending.Poll()) { _=new HeapNode(a,null); if (++polls>2000) return -999; }
        if (pending.State!=DeviceOperationState.Completed || pending.NativeResult!=0) return -998;
        int sum=read[0]+read[138]; for (int i=1;i<138;i++) sum+=read[i];
        return sum+pending.Transferred*1000;
    }
    public static int SpiAsyncWords(int a,int b)
    {
        using var device=SpiDevice.Create(new SpiConnectionSettings(1,a&7) {DataBitLength=16});
        var write=new ushort[33]; var read=new ushort[33];
        for (int i=0;i<33;i++) write[i]=(ushort)(a+b+i);
        using var pending=device.BeginTransferFullDuplex(write,read);
        int polls=0; while (!pending.Poll()) { _=new HeapNode(b,null); if (++polls>2000) return -999; }
        if (pending.State!=DeviceOperationState.Completed) return -998;
        int sum=pending.Transferred*1000; for (int i=0;i<33;i++) sum+=read[i]; return sum;
    }
    public static int SpiAsyncCancel(int a,int b)
    {
        using var device=SpiDevice.Create(new SpiConnectionSettings(0,a&7));
        using var pending=device.BeginRead(new byte[70]);
        _=new HeapNode(a,null); pending.Cancel();
        return (int)pending.State*100+pending.NativeResult+pending.Transferred+b;
    }
    public static int SpiAsyncCleanup(int a,int b)
    {
        using var device=SpiDevice.Create(new SpiConnectionSettings(0,a&7));
        try { using var pending=device.BeginWrite(new byte[90]); throw new Exception("cleanup"); }
        catch (Exception) { }
        var read=new byte[1]; using var next=device.BeginRead(read);
        while (!next.Poll()) { _=new HeapNode(a,null); }
        return read[0]+100+b;
    }
    public static int SpiAsyncBusy(int a,int b)
    {
        using var device=SpiDevice.Create(new SpiConnectionSettings(0,a&7));
        using var pending=device.BeginRead(new byte[1]); int result=0;
        try { device.Dispose(); } catch (InvalidOperationException) { result+=10; }
        try { device.WriteByte((byte)a); } catch (InvalidOperationException) { result+=20; }
        pending.Cancel(); return result+b;
    }
    public static int I2cAsyncCombined(int a,int b)
    {
        using var device=I2cDevice.Create(new I2cConnectionSettings(0,0x20+(a&7),I2cBusSpeed.FastMode));
        var write=new byte[72]; var read=new byte[82]; read[0]=11; read[81]=22;
        for (int i=1;i<71;i++) write[i]=(byte)(a+b+i);
        using var pending=device.BeginWriteRead(new SpanByte(write,1,70),new SpanByte(read,1,80));
        int polls=0; while (!pending.Poll()) { _=new HeapNode(b,null); if (++polls>2000) return -999; }
        if (pending.State!=DeviceOperationState.Completed) return -998;
        for (int i=0;i<80;i++) if (read[i+1]!=(byte)(0x40+i)) return -997;
        return pending.Transferred*1000+pending.NativeResult*100+read[0]+read[81]+read[1]+read[80];
    }
    public static int I2cAsyncEmpty(int a,int b)
    {
        using var device=I2cDevice.Create(new I2cConnectionSettings(0,0x30));
        using var pending=device.BeginWriteRead(SpanByte.Empty,SpanByte.Empty);
        if (!pending.Poll() || pending.State!=DeviceOperationState.Completed) return -1;
        return pending.NativeResult*100+pending.Transferred+a+b;
    }
    public static int I2cAsyncCancel(int a,int b)
    {
        using var device=I2cDevice.Create(new I2cConnectionSettings(1,0x30));
        using var pending=device.BeginWriteRead(new byte[1],new byte[80]);
        _=new HeapNode(a,null); pending.Cancel();
        return (int)pending.State*100+pending.NativeResult+pending.Transferred+b;
    }
}
