using System.Device.Gpio;
using System.Device.Spi;
using System.Device.I2c;
namespace NilFramework.Samples;
public static class SerialCases
{
    public static int SpanSlices(int a,int b)
    {
        var data=new byte[] {11,(byte)a,(byte)b,22};
        var span=new SpanByte(data,1,2); span[0]=(byte)(a+b);
        byte[] copy=span.Slice(0,1).ToArray();
        _=new HeapNode(9,null);
        return copy[0]+span[1]+data[0]+data[3];
    }
    public static int SpanOverlap(int a,int b)
    {
        var data=new byte[] {(byte)a,(byte)b,3,4,5};
        var span=new SpanByte(data); span.Slice(0,4).CopyTo(span.Slice(1,4));
        return data[0]+data[1]+data[2]+data[3]+data[4];
    }
    public static int SpanBounds(int a,int b)
    {
        int result=SpanByte.Empty.IsEmpty ? 10 : 0;
        try { _=new SpanByte(null,0,1); } catch (ArgumentOutOfRangeException) { result+=20; }
        var span=new SpanByte(new byte[] {1,2});
        try { _=span.Slice(-1); } catch (ArgumentOutOfRangeException) { result+=30; }
        return result+a+b;
    }
    public static int SpiBytes(int a,int b)
    {
        var settings=new SpiConnectionSettings(0,a&7) {Mode=SpiMode.Mode3};
        using var device=SpiDevice.Create(settings);
        settings.ClockFrequency=1;
        var copy=device.ConnectionSettings; copy.Mode=SpiMode.Mode1;
        var write=new byte[] {99,(byte)a,(byte)b,88}; var read=new byte[] {11,0,0,22};
        device.TransferFullDuplex(new SpanByte(write,1,2),new SpanByte(read,1,2));
        return read[0]+read[1]+read[2]+read[3]+device.ConnectionSettings.ClockFrequency+(int)device.ConnectionSettings.Mode;
    }
    public static int SpiWords(int a,int b)
    {
        using var device=SpiDevice.Create(new SpiConnectionSettings(1,a&7) {DataBitLength=16});
        var write=new ushort[] {(ushort)a,(ushort)b}; var read=new ushort[2];
        device.TransferFullDuplex(write,read); return read[0]+read[1];
    }
    public static int SpiCleanup(int a,int b)
    {
        int result=0;
        try { using var device=SpiDevice.Create(new SpiConnectionSettings(0,a&7)); device.WriteByte((byte)a); throw new Exception("test"); }
        catch (Exception) { result=100; }
        using var next=SpiDevice.Create(new SpiConnectionSettings(0,a&7)); return result+next.ReadByte()+b;
    }
    public static int SpiPinConflict(int a,int b)
    {
        using var gpio=new GpioController(); using var pin=gpio.OpenPin(a&7,PinMode.Output);
        try { using var device=SpiDevice.Create(new SpiConnectionSettings(0,a&7)); return -1; }
        catch (InvalidOperationException) { return 10+b; }
    }
    public static int I2cAtomic(int a,int b)
    {
        using var device=I2cDevice.Create(new I2cConnectionSettings(0,0x20+(a&7),I2cBusSpeed.FastMode));
        var write=new byte[] {99,(byte)a,(byte)b,88}; var read=new byte[] {11,0,0,22};
        I2cTransferResult result=device.WriteRead(new SpanByte(write,1,2),new SpanByte(read,1,2));
        return (int)result.BytesTransferred*1000+(int)result.Status*100+read[0]+read[1]+read[2]+read[3];
    }
    public static int I2cStatuses(int a,int b)
    {
        using var device=I2cDevice.Create(new I2cConnectionSettings(1,0x55+(a&3)));
        var result=device.WriteRead(new byte[] {(byte)b},new byte[3]);
        return (int)result.Status*100+(int)result.BytesTransferred;
    }
    public static int I2cBytes(int a,int b)
    {
        using var device=I2cDevice.Create(new I2cConnectionSettings(0,0x30));
        var result=device.WriteByte((byte)a); return device.ReadByte()+(int)result.BytesTransferred+b;
    }
    public static int I2cCleanup(int a,int b)
    {
        try { using var device=I2cDevice.Create(new I2cConnectionSettings(0,0x30)); throw new Exception("test"); }
        catch (Exception) { }
        using var next=I2cDevice.Create(new I2cConnectionSettings(0,0x30)); return next.ReadByte()+a+b;
    }
}
