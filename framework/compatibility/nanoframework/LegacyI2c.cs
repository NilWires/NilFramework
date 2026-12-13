using System;using Modern=System.Device.I2c;
namespace Windows.Devices.I2c;
public enum I2cBusSpeed {StandardMode=0,FastMode=1}
public enum I2cSharingMode {Exclusive=0,Shared=1}
public enum I2cTransferStatus {FullTransfer=0,ClockStretchTimeout=1,PartialTransfer=2,SlaveAddressNotAcknowledged=3,UnknownError=4}
public struct I2cTransferResult {public uint BytesTransferred {get;set;}public I2cTransferStatus Status {get;set;}}
public sealed class I2cConnectionSettings {
 private int address;public I2cConnectionSettings(int slaveAddress){SlaveAddress=slaveAddress;}
 public int SlaveAddress {get=>address;set{if(value!=0 && (value<8 || value>119))throw new ArgumentOutOfRangeException(nameof(value));address=value;}}
 public I2cBusSpeed BusSpeed {get;set;}public I2cSharingMode SharingMode {get;set;}
 internal I2cConnectionSettings Copy()=>new I2cConnectionSettings(address){BusSpeed=BusSpeed,SharingMode=SharingMode};
}
public class I2cDeviceAlreadyInUseException : Exception {public override string ToString()=>Message;}
public sealed class I2cDevice : IDisposable {
 private sealed class Entry {internal int bus,address,references,slot;internal bool failedClose;internal I2cConnectionSettings settings;internal Modern.I2cDevice device;}
 private static Entry[] entries;private Entry entry;private readonly I2cConnectionSettings settings;private readonly string id;
 private I2cDevice(string id,I2cConnectionSettings settings){this.id=id;this.settings=settings;}
 public I2cConnectionSettings ConnectionSettings=>settings.Copy();public string DeviceId=>id;
 public static I2cDevice FromId(string i2cBus,I2cConnectionSettings settings){int bus=NilFramework.Compatibility.LegacyBusId.Parse(i2cBus,"I2C");if(settings==null)throw new ArgumentNullException(nameof(settings));if((uint)settings.BusSpeed>1 || (uint)settings.SharingMode>1)throw new ArgumentException("Invalid I2C settings.");var copy=settings.Copy();var result=new I2cDevice(i2cBus,copy);if(entries==null)entries=new Entry[8];int free=-1;
  for(int i=0;i<entries.Length;i++){var e=entries[i];if(e==null){if(free<0)free=i;continue;}if(e.bus==bus && e.address==copy.SlaveAddress){if(e.failedClose)throw new InvalidOperationException("The shared device requires close recovery.");if(e.settings.SharingMode!=I2cSharingMode.Shared || copy.SharingMode!=I2cSharingMode.Shared)throw new I2cDeviceAlreadyInUseException();if(e.settings.BusSpeed!=copy.BusSpeed)throw new ArgumentException("Shared I2C settings must match.");e.references++;result.entry=e;return result;}}
  if(free<0)throw new InvalidOperationException("Legacy I2C lease budget exceeded.");var opened=new Entry{bus=bus,address=copy.SlaveAddress,references=1,slot=free,settings=copy};opened.device=Modern.I2cDevice.Create(new Modern.I2cConnectionSettings(bus,copy.SlaveAddress,(Modern.I2cBusSpeed)copy.BusSpeed));entries[free]=opened;result.entry=opened;return result;
 }
 public static string GetDeviceSelector(string friendlyName){NilFramework.Compatibility.LegacyBusId.Parse(friendlyName,"I2C");return friendlyName;}
 public static string GetDeviceSelector()=>throw new NotSupportedException("Enumerate selectors through explicit board configuration.");
 private Modern.I2cDevice Device(){if(entry==null)throw new ObjectDisposedException(nameof(I2cDevice));if(entry.failedClose)throw new InvalidOperationException("I2C close requires recovery.");return entry.device;}
 private static I2cTransferResult Convert(Modern.I2cTransferResult result)=>new I2cTransferResult{BytesTransferred=result.BytesTransferred,Status=result.Status==Modern.I2cTransferStatus.UnknownError?I2cTransferStatus.UnknownError:(I2cTransferStatus)((int)result.Status-1)};
 private static void Complete(I2cTransferResult result){if(result.Status!=I2cTransferStatus.FullTransfer)throw new InvalidOperationException("I2C transfer was incomplete.");}
 public I2cTransferResult ReadPartial(byte[] buffer){if(buffer==null)throw new ArgumentNullException(nameof(buffer));return Convert(Device().Read(buffer));}
 public I2cTransferResult WritePartial(byte[] buffer){if(buffer==null)throw new ArgumentNullException(nameof(buffer));return Convert(Device().Write(buffer));}
 public I2cTransferResult WriteReadPartial(byte[] writeBuffer,byte[] readBuffer){if(writeBuffer==null || readBuffer==null)throw new ArgumentNullException("buffer");return Convert(Device().WriteRead(writeBuffer,readBuffer));}
 public void Read(byte[] buffer)=>Complete(ReadPartial(buffer));public void Write(byte[] buffer)=>Complete(WritePartial(buffer));public void WriteRead(byte[] writeBuffer,byte[] readBuffer)=>Complete(WriteReadPartial(writeBuffer,readBuffer));
 public void Dispose(){if(entry==null)return;var owned=entry;if(owned.references==1){try{owned.device.Dispose();}catch{owned.failedClose=true;throw;}entries[owned.slot]=null;}owned.references--;entry=null;}
}
