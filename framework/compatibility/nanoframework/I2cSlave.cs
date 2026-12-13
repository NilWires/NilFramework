using System;
using System.Runtime.InteropServices;
namespace System.Device.I2c;
// Serialized-owner byte stream. SDK ISR callbacks copy only into native staging.
// No finalizer: callers must Dispose, as with other compact native resources.
public class I2cSlaveDevice : IDisposable {
 private int handle;
 private readonly byte[] single=new byte[1];
 public int BusId {get;}
 public int DeviceAddress {get;}
 public I2cSlaveDevice(int busId,int deviceAddress){
  if(busId<0)throw new ArgumentOutOfRangeException(nameof(busId));
  if(deviceAddress<8 || deviceAddress>119)throw new ArgumentOutOfRangeException(nameof(deviceAddress));
  BusId=busId;DeviceAddress=deviceAddress;
#if NILFRAMEWORK_ESP32
  int token=Open(busId,deviceAddress);
  if(token== -2 || token== -3)throw new ArgumentException("I2C bus is invalid or already in use.",nameof(busId));
  Check(token);if(token==0)throw new InvalidOperationException("Invalid slave handle.");handle=token;
#else
  throw new NotSupportedException("No I2C slave provider is installed for this platform.");
#endif
 }
 private static void Check(int status){if(status== -6)throw new NotSupportedException("I2C slave requires an installed SDK provider.");if(status<0)throw new InvalidOperationException("I2C slave operation failed.");}
 private void Validate(int timeout){if(handle==0)throw new InvalidOperationException("I2C slave is disposed.");if(timeout< -1)throw new ArgumentOutOfRangeException(nameof(timeout));}
 public int Read(SpanByte buffer,int timeout=-1){Validate(timeout);
#if NILFRAMEWORK_ESP32
  int n=NativeRead(handle,buffer.Data,buffer.Offset,buffer.Length,timeout);Check(n);if(n>buffer.Length)throw new InvalidOperationException("Invalid slave read count.");return n;
#else
  throw new NotSupportedException();
#endif
 }
 public int Write(SpanByte buffer,int timeout=-1){Validate(timeout);
#if NILFRAMEWORK_ESP32
  int n=NativeWrite(handle,buffer.Data,buffer.Offset,buffer.Length,timeout);Check(n);if(n>buffer.Length)throw new InvalidOperationException("Invalid slave write count.");return n;
#else
  throw new NotSupportedException();
#endif
 }
 public bool ReadByte(out byte value,int timeout=-1){value=0;int n=Read(single,timeout);if(n!=1)return false;value=single[0];return true;}
 public bool WriteByte(byte value,int timeout=-1){single[0]=value;return Write(single,timeout)==1;}
 public void Dispose(){Dispose(true);GC.SuppressFinalize(this);}
 protected virtual void Dispose(bool disposing){
#if NILFRAMEWORK_ESP32
  if(handle==0)return;Check(Close(handle));handle=0;
#endif
 }
 [DllImport("nilframework",EntryPoint="hex_i2c_slave_open",CallingConvention=CallingConvention.Cdecl)]private static extern int Open(int bus,int address);
 [DllImport("nilframework",EntryPoint="hex_i2c_slave_close",CallingConvention=CallingConvention.Cdecl)]private static extern int Close(int token);
 [DllImport("nilframework",EntryPoint="hex_i2c_slave_read",CallingConvention=CallingConvention.Cdecl)]private static extern int NativeRead(int token,byte[] bytes,int offset,int count,int timeout);
 [DllImport("nilframework",EntryPoint="hex_i2c_slave_write",CallingConvention=CallingConvention.Cdecl)]private static extern int NativeWrite(int token,byte[] bytes,int offset,int count,int timeout);
}
