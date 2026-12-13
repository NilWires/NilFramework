using System;
using System.Runtime.InteropServices;
namespace System.Device.Dac;
public class DacChannelAlreadyInUseException : Exception {public override string ToString()=>Message;}
public sealed class DacController {
 private static DacController defaultController;
 private readonly int ordinal;
 private DacController(int ordinal){this.ordinal=ordinal;}
 internal static int Check(int value){if(value==-6)throw new NotSupportedException("DAC provider/capability is not installed.");if(value==-4)throw new ObjectDisposedException("DacChannel");if(value<0)throw new InvalidOperationException("DAC operation failed: "+value.ToString());return value;}
 public int ChannelCount=>Check(Info(ordinal,1));
 public int ResolutionInBits=>Check(Info(ordinal,2));
 public static string GetDeviceSelector(){int n=Check(Count());if(n>4)throw new InvalidOperationException("Invalid DAC capabilities.");string text="";for(int i=0;i<n;i++)text+=(i==0?"":",")+"DAC"+Check(Info(i,0)).ToString();return text;}
 public static DacController GetDefault(){if(Check(Count())==0)return null;if(defaultController==null)defaultController=new DacController(0);return defaultController;}
 public DacChannel OpenChannel(int channelNumber){
  if(channelNumber<0 || channelNumber>=ChannelCount)throw new ArgumentOutOfRangeException(nameof(channelNumber));
  var result=new DacChannel(this);int handle=Open(ordinal,channelNumber);if(handle==-3)throw new DacChannelAlreadyInUseException();result.Attach(Check(handle));return result;
 }
 [DllImport("nilframework",EntryPoint="hex_dac_count",CallingConvention=CallingConvention.Cdecl)]static extern int Count();
 [DllImport("nilframework",EntryPoint="hex_dac_info",CallingConvention=CallingConvention.Cdecl)]static extern int Info(int ordinal,int field);
 [DllImport("nilframework",EntryPoint="hex_dac_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open(int ordinal,int channel);
}
public sealed class DacChannel : IDisposable {
 private int handle;
 public DacController Controller {get;}
 internal DacChannel(DacController controller){Controller=controller;}
 internal void Attach(int value){if(value==0)throw new InvalidOperationException("Invalid DAC handle.");handle=value;}
 public void WriteValue(ushort value){if(handle==0)throw new ObjectDisposedException(nameof(DacChannel));if((uint)value>=(1u<<Controller.ResolutionInBits))throw new ArgumentOutOfRangeException(nameof(value));DacController.Check(Write(handle,value));}
 public void Dispose(){if(handle==0)return;DacController.Check(Close(handle));handle=0;}
 [DllImport("nilframework",EntryPoint="hex_dac_write",CallingConvention=CallingConvention.Cdecl)]static extern int Write(int token,int value);
 [DllImport("nilframework",EntryPoint="hex_dac_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int token);
}
