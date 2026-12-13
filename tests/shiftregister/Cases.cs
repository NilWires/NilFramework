using System;
using System.Device.Gpio;
using System.Device.Spi;
using System.Runtime.InteropServices;
using System.Threading;
using Iot.Device.Multiplexing;
namespace ShiftTests;
public static class Cases
{
    static void Check(bool value){if(!value)throw new InvalidOperationException("Shift register assertion");}
    [DllImport("nilframework",EntryPoint="shift_trace_reset",CallingConvention=CallingConvention.Cdecl)] static extern void Reset();
    [DllImport("nilframework",EntryPoint="shift_trace_count",CallingConvention=CallingConvention.Cdecl)] static extern int Count();
    [DllImport("nilframework",EntryPoint="shift_trace_pin",CallingConvention=CallingConvention.Cdecl)] static extern int Pin(int index);
    [DllImport("nilframework",EntryPoint="shift_trace_value",CallingConvention=CallingConvention.Cdecl)] static extern int Value(int index);
    [DllImport("nilframework",EntryPoint="shift_spi_count",CallingConvention=CallingConvention.Cdecl)] static extern int SpiCount();
    [DllImport("nilframework",EntryPoint="shift_spi_byte",CallingConvention=CallingConvention.Cdecl)] static extern int SpiByte(int index);
    static void Write(int index,int pin,int value){Check(Pin(index)==pin && Value(index)==value);}
    static void ByteTrace(int value,bool latch)
    {
        Check(Count()==32+(latch?2:0));
        for(int bit=0;bit<8;bit++)
        {
            int index=bit*4;Write(index,16,(value>>(7-bit))&1);Write(index+1,20,1);Write(index+2,16,0);Write(index+3,20,0);
        }
        if(latch){Write(32,21,1);Write(33,21,0);}
    }
    public static int Gpio()
    {
        using var controller=new GpioController();
        var mapping=new Sn74hc595PinMapping(16,20,21,12,25);
        using var register=new Sn74hc595(mapping,8,controller,false);
        Check(register.UsesGpio && !register.UsesSpi && register.BitLength==8);
        Reset();register.ShiftByte(0xa5);ByteTrace(0xa5,true);
        Reset();register.ShiftByte(0x3c,false);ByteTrace(0x3c,false);
        Reset();register.OutputEnable=false;register.OutputEnable=true;
        Check(Count()==2);Write(0,12,1);Write(1,12,0);
        Reset();register.ClearStorage();Check(Count()==4);Write(0,25,0);Write(1,25,1);Write(2,21,1);Write(3,21,0);
        IOutputSegment segment=register;segment.Write((byte)0x96);
        Reset();segment.Display(new CancellationToken(true));ByteTrace(0x96,true);
        using(var cancel=new CancellationTokenSource())
        {
            cancel.CancelAfter(3);Reset();segment.Display(cancel.Token);ByteTrace(0x96,true);Check(cancel.IsCancellationRequested);
        }
        Reset();segment.TurnOffAll();ByteTrace(0,true);
        register.Dispose();Check(controller.IsPinOpen(16));
        // The borrowed controller owns its open pins until the caller closes it.
        return 255;
    }
    public static int Spi()
    {
        using(var register=new ShiftRegister(SpiDevice.Create(new SpiConnectionSettings(0,17){ClockFrequency=500000}),16))
        {
            Check(register.UsesSpi && !register.UsesGpio && register.Length==16);
            Reset();register.ShiftByte(0xa5);register.ShiftByte(0x3c,false);
            Check(SpiCount()==2 && SpiByte(0)==0xa5 && SpiByte(1)==0x3c && Count()==4);
            Write(0,17,0);Write(1,17,1);Write(2,17,0);Write(3,17,1);
            Reset();register.ShiftClear();Check(SpiCount()==2 && SpiByte(0)==0 && SpiByte(1)==0);
        }
        using var reopened=SpiDevice.Create(new SpiConnectionSettings(0,17){ClockFrequency=500000});
        return 255;
    }
}
