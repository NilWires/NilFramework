using System;using Modern=System.Device.Spi;
namespace Windows.Devices.Spi;
public enum SpiMode {Mode0=0,Mode1=1,Mode2=2,Mode3=3}
public enum SpiSharingMode {Exclusive=0,Shared=1}
public enum DataBitOrder {MSB=0,LSB=1}
public sealed class SpiConnectionSettings {
 public SpiConnectionSettings(int chipSelectLine){ChipSelectLine=chipSelectLine;}public int ChipSelectLine {get;}
 public int ClockFrequency {get;set;}=1000000;public int DataBitLength {get;set;}=8;public SpiMode Mode {get;set;}public SpiSharingMode SharingMode {get;set;}public DataBitOrder BitOrder {get;set;}
 internal SpiConnectionSettings Copy()=>new SpiConnectionSettings(ChipSelectLine){ClockFrequency=ClockFrequency,DataBitLength=DataBitLength,Mode=Mode,SharingMode=SharingMode,BitOrder=BitOrder};
}
public sealed class SpiBusInfo {internal SpiBusInfo(Modern.SpiBusInfo value){MinClockFrequency=value.MinClockFrequency;MaxClockFrequency=value.MaxClockFrequency;}public int MinClockFrequency {get;}public int MaxClockFrequency {get;}public int[] SupportedDataBitLengths=>new int[]{8,16};public int ChipSelectLineCount=>throw new NotSupportedException("Chip-select capabilities are board-specific.");}
public class SpiDeviceAlreadyInUseException : Exception {public override string ToString()=>Message;}
public sealed class SpiDevice : IDisposable {
 private sealed class Entry {internal int bus,references,slot;internal bool failedClose;internal SpiConnectionSettings settings;internal Modern.SpiDevice device;}
 private static Entry[] entries;private Entry entry;private readonly SpiConnectionSettings settings;private readonly string id;
 private SpiDevice(string id,SpiConnectionSettings settings){this.id=id;this.settings=settings;}
 public SpiConnectionSettings ConnectionSettings=>settings.Copy();public string DeviceId=>id;
 public static SpiDevice FromId(string busId,SpiConnectionSettings settings){int bus=NilFramework.Compatibility.LegacyBusId.Parse(busId,"SPI");if(settings==null)throw new ArgumentNullException(nameof(settings));if((uint)settings.SharingMode>1 || (uint)settings.Mode>3 || (uint)settings.BitOrder>1)throw new ArgumentException("Invalid SPI settings.");var copy=settings.Copy();var result=new SpiDevice(busId,copy);if(entries==null)entries=new Entry[8];int free=-1;
  for(int i=0;i<entries.Length;i++){var e=entries[i];if(e==null){if(free<0)free=i;continue;}if(e.bus==bus && e.settings.ChipSelectLine==copy.ChipSelectLine){if(e.failedClose)throw new InvalidOperationException("The shared device requires close recovery.");if(e.settings.SharingMode!=SpiSharingMode.Shared || copy.SharingMode!=SpiSharingMode.Shared)throw new SpiDeviceAlreadyInUseException();if(e.settings.ClockFrequency!=copy.ClockFrequency || e.settings.DataBitLength!=copy.DataBitLength || e.settings.Mode!=copy.Mode || e.settings.BitOrder!=copy.BitOrder)throw new ArgumentException("Shared SPI settings must match.");e.references++;result.entry=e;return result;}}
  if(free<0)throw new InvalidOperationException("Legacy SPI lease budget exceeded.");var opened=new Entry{bus=bus,references=1,slot=free,settings=copy};opened.device=Modern.SpiDevice.Create(new Modern.SpiConnectionSettings(bus,copy.ChipSelectLine){ClockFrequency=copy.ClockFrequency,DataBitLength=copy.DataBitLength,Mode=(Modern.SpiMode)copy.Mode,DataFlow=(Modern.DataFlow)copy.BitOrder});entries[free]=opened;result.entry=opened;return result;
 }
 public static SpiBusInfo GetBusInfo(string busId)=>new SpiBusInfo(Modern.SpiDevice.GetBusInfo(NilFramework.Compatibility.LegacyBusId.Parse(busId,"SPI")));
 public static string GetDeviceSelector(string friendlyName){NilFramework.Compatibility.LegacyBusId.Parse(friendlyName,"SPI");return friendlyName;}
 public static string GetDeviceSelector()=>throw new NotSupportedException("Enumerate selectors through explicit board configuration.");
 private Modern.SpiDevice Device(){if(entry==null)throw new ObjectDisposedException(nameof(SpiDevice));if(entry.failedClose)throw new InvalidOperationException("SPI close requires recovery.");return entry.device;}
 public void Read(byte[] buffer){if(buffer==null)throw new ArgumentNullException(nameof(buffer));Device().Read(buffer);}public void Write(byte[] buffer){if(buffer==null)throw new ArgumentNullException(nameof(buffer));Device().Write(buffer);}
 public void Read(ushort[] buffer)=>Device().Read(buffer);public void Write(ushort[] buffer)=>Device().Write(buffer);
 public void TransferFullDuplex(byte[] writeBuffer,byte[] readBuffer){if(writeBuffer==null || readBuffer==null)throw new ArgumentNullException("buffer");Device().TransferFullDuplex(writeBuffer,readBuffer);}
 public void TransferFullDuplex(ushort[] writeBuffer,ushort[] readBuffer)=>Device().TransferFullDuplex(writeBuffer,readBuffer);
 // One in-place full-duplex transaction holds CS for write bytes + dummy clocks;
 // discard the prefix RX. Never split this into separately selected Write/Read.
 public void TransferSequential(byte[] writeBuffer,byte[] readBuffer){var device=Device();if(writeBuffer==null || readBuffer==null)throw new ArgumentNullException("buffer");if(writeBuffer.Length>int.MaxValue-readBuffer.Length)throw new ArgumentOutOfRangeException("buffer");var wire=new byte[writeBuffer.Length+readBuffer.Length];Array.Copy(writeBuffer,wire,writeBuffer.Length);device.TransferFullDuplex(wire,wire);Array.Copy(wire,writeBuffer.Length,readBuffer,0,readBuffer.Length);}
 public void TransferSequential(ushort[] writeBuffer,ushort[] readBuffer){var device=Device();if(writeBuffer==null || readBuffer==null)throw new ArgumentNullException("buffer");if(writeBuffer.Length>int.MaxValue-readBuffer.Length)throw new ArgumentOutOfRangeException("buffer");var wire=new ushort[writeBuffer.Length+readBuffer.Length];Array.Copy(writeBuffer,wire,writeBuffer.Length);device.TransferFullDuplex(wire,wire);Array.Copy(wire,writeBuffer.Length,readBuffer,0,readBuffer.Length);}
 public void Dispose(){if(entry==null)return;var owned=entry;if(owned.references==1){try{owned.device.Dispose();}catch{owned.failedClose=true;throw;}entries[owned.slot]=null;}owned.references--;entry=null;}
}
