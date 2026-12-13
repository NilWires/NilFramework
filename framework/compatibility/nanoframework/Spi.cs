using System;
using System.Device.Gpio;
namespace System.Device.Spi;

public enum SpiMode { Mode0=0, Mode1=1, Mode2=2, Mode3=3 }
public enum DataFlow { MsbFirst=0, LsbFirst=1 }
public enum SpiBusConfiguration { FullDuplex=0, HalfDuplex=1, Simplex=2 }
public sealed class SpiBusInfo {
    public int MinClockFrequency {get;}
    public int MaxClockFrequency {get;}
    internal SpiBusInfo(int minimum,int maximum){MinClockFrequency=minimum;MaxClockFrequency=maximum;}
}

public sealed class SpiConnectionSettings
{
    public int BusId { get; set; }
    public int ChipSelectLine { get; set; }
    public int ClockFrequency { get; set; }=500_000;
    public int DataBitLength { get; set; }=8;
    public SpiMode Mode { get; set; }
    public DataFlow DataFlow { get; set; }
    public PinValue ChipSelectLineActiveState { get; set; }
    public SpiBusConfiguration Configuration { get; set; }
    public SpiConnectionSettings(int busId,int chipSelectLine=-1) { BusId=busId; ChipSelectLine=chipSelectLine; }
    internal SpiConnectionSettings Copy() => new SpiConnectionSettings(BusId,ChipSelectLine) {
        ClockFrequency=ClockFrequency, DataBitLength=DataBitLength, Mode=Mode, DataFlow=DataFlow,
        ChipSelectLineActiveState=ChipSelectLineActiveState, Configuration=Configuration
    };
}
public partial class SpiDevice : IDisposable
{
    public static SpiBusInfo GetBusInfo(int busId){
        if(busId<0)throw new ArgumentOutOfRangeException(nameof(busId));
        int minimum=BusInfo(busId,0),maximum=BusInfo(busId,1);
        if(minimum== -2 || maximum== -2)throw new ArgumentOutOfRangeException(nameof(busId));
        if(minimum== -6 || maximum== -6)throw new NotSupportedException("SPI bus is not advertised by this board.");
        Check(minimum);Check(maximum);
        if(minimum<1 || maximum<minimum)throw new InvalidOperationException("Invalid SPI clock capabilities.");
        return new SpiBusInfo(minimum,maximum);
    }
    private readonly SpiConnectionSettings settings;
    private int handle=-1;
    public SpiDevice(SpiConnectionSettings settings)
    {
        if (settings==null) throw new ArgumentNullException("settings");
        if (settings.BusId<0 || settings.ChipSelectLine< -1 || settings.ClockFrequency<=0 ||
            (settings.DataBitLength!=8 && settings.DataBitLength!=16) || (int)settings.Mode<0 || (int)settings.Mode>3 ||
            (int)settings.DataFlow<0 || (int)settings.DataFlow>1 || (int)settings.Configuration<0 || (int)settings.Configuration>2)
            throw new ArgumentException("Invalid SPI settings.","settings");
        this.settings=settings.Copy(); // All allocating work precedes native resource acquisition.
        int opened=Open(settings.BusId,settings.ChipSelectLine,settings.ClockFrequency,(int)settings.Mode,
            (int)settings.DataFlow,settings.DataBitLength,(int)settings.ChipSelectLineActiveState,(int)settings.Configuration);
        if(opened== -12)throw new SpiDeviceAlreadyInUseException();
        Check(opened); handle=opened;
    }
    public static SpiDevice Create(SpiConnectionSettings settings) => new SpiDevice(settings);
    public SpiConnectionSettings ConnectionSettings => settings.Copy();
    private void Validate() { if (handle<0) throw new InvalidOperationException("SPI device is disposed."); }
    private static void Check(int status) { if (status<0) throw new InvalidOperationException("SPI adapter failed."); }
    private void Transfer(SpanByte write,SpanByte read,int operation)
    {
        Validate();
        if (operation==2 && (settings.Configuration!=SpiBusConfiguration.FullDuplex || write.Length!=read.Length))
            throw new InvalidOperationException("Full duplex requires matching buffers and configuration.");
        if (operation==1 && settings.Configuration==SpiBusConfiguration.Simplex) throw new InvalidOperationException("Simplex SPI cannot read.");
        Check(Transfer8(handle,write.Data,write.Offset,write.Length,read.Data,read.Offset,read.Length,operation,8));
    }
    public void Write(SpanByte buffer) => Transfer(buffer,SpanByte.Empty,0);
    public void Read(SpanByte buffer) => Transfer(SpanByte.Empty,buffer,1);
    public void TransferFullDuplex(SpanByte writeBuffer,SpanByte readBuffer) => Transfer(writeBuffer,readBuffer,2);
    private void Transfer(ushort[] write,ushort[] read,int operation)
    {
        Validate(); if (write==null || read==null) throw new ArgumentNullException("buffer");
        if (operation==2 && (settings.Configuration!=SpiBusConfiguration.FullDuplex || write.Length!=read.Length))
            throw new InvalidOperationException("Full duplex requires matching buffers and configuration.");
        if (operation==1 && settings.Configuration==SpiBusConfiguration.Simplex) throw new InvalidOperationException("Simplex SPI cannot read.");
        Check(Transfer16(handle,write,0,write.Length,read,0,read.Length,operation,16));
    }
    public void Write(ushort[] buffer) => Transfer(buffer,new ushort[0],0);
    public void Read(ushort[] buffer) => Transfer(new ushort[0],buffer,1);
    public void TransferFullDuplex(ushort[] writeBuffer,ushort[] readBuffer) => Transfer(writeBuffer,readBuffer,2);
    public byte ReadByte() { var value=new byte[1]; Read(new SpanByte(value)); return value[0]; }
    public void WriteByte(byte value) => Write(new SpanByte(new byte[] {value}));
    private NilFramework.Devices.DeviceOperation Begin(SpanByte write,SpanByte read,int operation)
    {
        Validate();
        var pending=new NilFramework.Devices.DeviceOperation(this); // Allocate before acquiring native resources.
        return pending.Attach(Start8(handle,write.Data,write.Offset,write.Length,read.Data,read.Offset,read.Length,operation,8));
    }
    public NilFramework.Devices.DeviceOperation BeginWrite(SpanByte buffer) => Begin(buffer,SpanByte.Empty,0);
    public NilFramework.Devices.DeviceOperation BeginRead(SpanByte buffer) => Begin(SpanByte.Empty,buffer,1);
    public NilFramework.Devices.DeviceOperation BeginTransferFullDuplex(SpanByte write,SpanByte read) => Begin(write,read,2);
    private NilFramework.Devices.DeviceOperation Begin(ushort[] write,ushort[] read,int operation)
    {
        Validate(); if (write==null || read==null) throw new ArgumentNullException("buffer");
        var pending=new NilFramework.Devices.DeviceOperation(this);
        return pending.Attach(Start16(handle,write,0,write.Length,read,0,read.Length,operation,16));
    }
    public NilFramework.Devices.DeviceOperation BeginWrite(ushort[] buffer) => Begin(buffer,new ushort[0],0);
    public NilFramework.Devices.DeviceOperation BeginRead(ushort[] buffer) => Begin(new ushort[0],buffer,1);
    public NilFramework.Devices.DeviceOperation BeginTransferFullDuplex(ushort[] write,ushort[] read) => Begin(write,read,2);
    public void Dispose() => Dispose(true);
    protected void Dispose(bool disposing) { if (handle<0) return; Check(Close(handle)); handle=-1; }

}
