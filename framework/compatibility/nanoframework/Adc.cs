using System;
using System.Runtime.InteropServices;
namespace System.Device.Adc;

public enum AdcChannelMode { SingleEnded=0, Differential=1 }
public abstract class AdcControllerBase {
    public abstract int ChannelCount { get; }
    public abstract int ResolutionInBits { get; }
    public abstract int MinValue { get; }
    public abstract int MaxValue { get; }
    public abstract AdcChannelMode ChannelMode { get; set; }
    public abstract bool IsChannelModeSupported(AdcChannelMode channelMode);
    public abstract AdcChannel OpenChannel(int channelNumber);
}
public class AdcController : AdcControllerBase {
    private readonly int count,bits;
    public AdcController() { count=AdcNative.Info(0); AdcNative.Check(count); bits=AdcNative.Info(1); AdcNative.Check(bits); if(bits<1 || bits>16)throw new InvalidOperationException("Invalid ADC resolution."); }
    public override int ChannelCount=>count;
    public override int ResolutionInBits=>bits;
    public override int MinValue=>0;
    public override int MaxValue=>(1<<bits)-1;
    public override AdcChannelMode ChannelMode { get=>AdcChannelMode.SingleEnded; set { if(!IsChannelModeSupported(value))throw new NotSupportedException("ADC mode is not supported."); } }
    public override bool IsChannelModeSupported(AdcChannelMode channelMode)=>channelMode==AdcChannelMode.SingleEnded;
    public override AdcChannel OpenChannel(int channelNumber) {
        if(channelNumber<0 || channelNumber>=count)throw new ArgumentOutOfRangeException("channelNumber");
        // Allocate before native acquisition; OOM cannot orphan the native channel.
        var channel=new AdcChannel(this);channel.Open(channelNumber);return channel;
    }
}
public abstract class AdcChannelBase {
    internal AdcController controller=null!;
    public AdcController Controller=>controller;
    public abstract int ReadValue();
    public double ReadRatio()=>ReadValue()/(double)Controller.MaxValue;
}
public class AdcChannel : AdcChannelBase, IDisposable {
    private int handle;
    internal AdcChannel(AdcController owner){controller=owner;}
    internal void Open(int channel){int token=AdcNative.Open(channel);AdcNative.Check(token);handle=token;}
    public override int ReadValue(){if(handle==0)throw new InvalidOperationException("ADC channel is disposed.");int value=AdcNative.Read(handle);AdcNative.Check(value);if(value>Controller.MaxValue)throw new InvalidOperationException("ADC sample outside the declared range.");return value;}
    public void Dispose(){if(handle==0)return;AdcNative.Check(AdcNative.Close(handle));handle=0;}
}
internal static class AdcNative {
    internal static void Check(int status){if(status<0)throw new InvalidOperationException("ADC adapter failed.");}
    [DllImport("nilframework",EntryPoint="hex_adc_info",CallingConvention=CallingConvention.Cdecl)] internal static extern int Info(int field);
    [DllImport("nilframework",EntryPoint="hex_adc_open",CallingConvention=CallingConvention.Cdecl)] internal static extern int Open(int channel);
    [DllImport("nilframework",EntryPoint="hex_adc_read",CallingConvention=CallingConvention.Cdecl)] internal static extern int Read(int handle);
    [DllImport("nilframework",EntryPoint="hex_adc_close",CallingConvention=CallingConvention.Cdecl)] internal static extern int Close(int handle);
}
