using System;using System.Runtime.InteropServices;
namespace System.Device.I2s;
[Flags]public enum I2sMode {Master=1,Slave=2,Tx=4,Rx=8,DacBuiltIn=16,AdcBuiltIn=32,Pdm=64}
public enum I2sBitsPerSample {Bit8=8,Bit16=16,Bit24=24,Bit32=32}
public enum I2sChannelFormat {RightLeft=0,AllRight=1,AllLeft=2,OnlyRight=3,OnlyLeft=4}
public enum I2sCommunicationFormat {I2S=1,Msb=3,PcmShort=4,PcmLong=12,Max=13}
public sealed class I2sConnectionSettings {
 public int BusId{get;set;}public int SampleRate{get;set;}=44100;public I2sMode Mode{get;set;}=I2sMode.Pdm;public I2sBitsPerSample BitsPerSample{get;set;}=I2sBitsPerSample.Bit16;public I2sChannelFormat ChannelFormat{get;set;}=I2sChannelFormat.RightLeft;public I2sCommunicationFormat CommunicationFormat{get;set;}=I2sCommunicationFormat.I2S;public int BufferSize{get;set;}=10000;
 public I2sConnectionSettings(int busId){BusId=busId;}
 internal I2sConnectionSettings(I2sConnectionSettings other){if(other==null)throw new ArgumentNullException(nameof(other));BusId=other.BusId;SampleRate=other.SampleRate;Mode=other.Mode;BitsPerSample=other.BitsPerSample;ChannelFormat=other.ChannelFormat;CommunicationFormat=other.CommunicationFormat;BufferSize=other.BufferSize;}
}
public class I2sDevice:IDisposable {
 private readonly I2sConnectionSettings settings;private int token;
 public I2sDevice(I2sConnectionSettings settings){this.settings=new I2sConnectionSettings(settings??throw new ArgumentNullException(nameof(settings)));token=Check(Open(this.settings.BusId,this.settings.SampleRate,(int)this.settings.Mode,(int)this.settings.BitsPerSample,(int)this.settings.ChannelFormat,(int)this.settings.CommunicationFormat,this.settings.BufferSize));if(token==0)throw new InvalidOperationException("Invalid I2S handle.");}
 public static I2sDevice Create(I2sConnectionSettings settings)=>new I2sDevice(settings);
 private void Alive(){if(token==0)throw new ObjectDisposedException(nameof(I2sDevice));}
 private static int Check(int status){if(status==-6)throw new NotSupportedException("I2S route/mode capability is not installed.");if(status==-2)throw new ArgumentException("Invalid I2S settings or frame alignment.");if(status==-7)throw new TimeoutException("I2S operation timed out.");if(status<0)throw new System.IO.IOException("I2S operation failed.");return status;}
 public I2sConnectionSettings ConnectionSettings {get{Alive();return new I2sConnectionSettings(settings);}}
 public void Read(SpanByte buffer){Alive();Check(Transfer(token,1,buffer.Data,buffer.Data.Length,buffer.Offset,buffer.Length));}
 public void Write(SpanByte buffer){Alive();Check(Transfer(token,0,buffer.Data,buffer.Data.Length,buffer.Offset,buffer.Length));}
 public void Dispose(){if(token==0)return;Check(Close(token));token=0;}
 [DllImport("nilframework",EntryPoint="hex_i2s_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open(int bus,int rate,int mode,int bits,int channels,int format,int bufferBytes);
 [DllImport("nilframework",EntryPoint="hex_i2s_transfer",CallingConvention=CallingConvention.Cdecl)]static extern int Transfer(int token,int read,byte[] buffer,int capacity,int offset,int length);
 [DllImport("nilframework",EntryPoint="hex_i2s_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int token);
}
