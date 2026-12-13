using System;
namespace System.Device.I2c;

public enum I2cBusSpeed { StandardMode=0, FastMode=1, FastModePlus=2 }
public enum I2cTransferStatus { UnknownError=0, FullTransfer=1, ClockStretchTimeout=2, PartialTransfer=3, SlaveAddressNotAcknowledged=4 }
public struct I2cTransferResult
{
    public uint BytesTransferred { get; }
    public I2cTransferStatus Status { get; }
    internal I2cTransferResult(int bytes,I2cTransferStatus status) { BytesTransferred=(uint)bytes; Status=status; }
}
public sealed class I2cConnectionSettings
{
    public int BusId { get; }
    public int DeviceAddress { get; }
    public I2cBusSpeed BusSpeed { get; }
    public I2cConnectionSettings(int busId,int deviceAddress) : this(busId,deviceAddress,I2cBusSpeed.StandardMode) { }
    public I2cConnectionSettings(int busId,int deviceAddress,I2cBusSpeed busSpeed) { BusId=busId; DeviceAddress=deviceAddress; BusSpeed=busSpeed; }
    internal I2cConnectionSettings Copy() => new I2cConnectionSettings(BusId,DeviceAddress,BusSpeed);
}
public partial class I2cDevice : IDisposable
{
    private readonly I2cConnectionSettings settings;
    private int handle=-1;
    public I2cDevice(I2cConnectionSettings settings)
    {
        if (settings==null) throw new ArgumentNullException("settings");
        if (settings.BusId<0 || settings.DeviceAddress<0 || settings.DeviceAddress>127 || (int)settings.BusSpeed<0 || (int)settings.BusSpeed>2)
            throw new ArgumentException("Invalid I2C settings.","settings");
        this.settings=settings.Copy();
        int opened=Open(settings.BusId,settings.DeviceAddress,(int)settings.BusSpeed);
        if (opened<0) throw new InvalidOperationException("I2C adapter failed."); handle=opened;
    }
    public static I2cDevice Create(I2cConnectionSettings settings) => new I2cDevice(settings);
    public I2cConnectionSettings ConnectionSettings => settings.Copy();
    private I2cTransferResult Transfer(SpanByte write,SpanByte read,int operation)
    {
        if (handle<0) throw new InvalidOperationException("I2C device is disposed.");
        if (write.Length>int.MaxValue-read.Length) throw new ArgumentOutOfRangeException("buffer");
        int transferred=0;
        int status=NativeTransfer(handle,write.Data,write.Offset,write.Length,read.Data,read.Offset,read.Length,operation,ref transferred);
        if (status<0 || status>4 || transferred<0 || transferred>write.Length+read.Length ||
            (status==(int)I2cTransferStatus.FullTransfer && transferred!=write.Length+read.Length))
            throw new InvalidOperationException("Invalid I2C adapter result.");
        return new I2cTransferResult(transferred,(I2cTransferStatus)status);
    }
    public I2cTransferResult Write(SpanByte buffer) => Transfer(buffer,SpanByte.Empty,0);
    public I2cTransferResult Read(SpanByte buffer) => Transfer(SpanByte.Empty,buffer,1);
    public I2cTransferResult WriteRead(SpanByte writeBuffer,SpanByte readBuffer) => Transfer(writeBuffer,readBuffer,2);
    public byte ReadByte()
    {
        var value=new byte[1]; var result=Read(new SpanByte(value));
        if (result.Status!=I2cTransferStatus.FullTransfer) throw new InvalidOperationException("I2C byte read failed.");
        return value[0];
    }
    public I2cTransferResult WriteByte(byte value) => Write(new SpanByte(new byte[] {value}));
    private NilFramework.Devices.DeviceOperation Begin(SpanByte write,SpanByte read,int operation)
    {
        if (handle<0) throw new InvalidOperationException("I2C device is disposed.");
        var pending=new NilFramework.Devices.DeviceOperation(this);
        return pending.Attach(NativeStart(handle,write.Data,write.Offset,write.Length,read.Data,read.Offset,read.Length,operation));
    }
    public NilFramework.Devices.DeviceOperation BeginWrite(SpanByte buffer) => Begin(buffer,SpanByte.Empty,0);
    public NilFramework.Devices.DeviceOperation BeginRead(SpanByte buffer) => Begin(SpanByte.Empty,buffer,1);
    public NilFramework.Devices.DeviceOperation BeginWriteRead(SpanByte write,SpanByte read) => Begin(write,read,2);
    public void Dispose() { if (handle<0) return; if (Close(handle)<0) throw new InvalidOperationException("I2C close failed."); handle=-1; }

}
