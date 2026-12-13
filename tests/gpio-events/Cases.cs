using System;
using System.Device.Gpio;
using System.Runtime.InteropServices;
using NilFramework.Scheduling;

namespace GpioEventTests;
public static class Cases
{
    [DllImport("nilframework",EntryPoint="model_edge",CallingConvention=CallingConvention.Cdecl)] private static extern void Edge(int pin,int edge);
    [DllImport("nilframework",EntryPoint="model_advance_ticks",CallingConvention=CallingConvention.Cdecl)] private static extern void Advance(long ticks);
    [DllImport("nilframework",EntryPoint="model_fail_irq",CallingConvention=CallingConvention.Cdecl)] private static extern void FailIrq();
    [DllImport("nilframework",EntryPoint="model_mask",CallingConvention=CallingConvention.Cdecl)] private static extern int Mask(int pin);
    [DllImport("nilframework",EntryPoint="model_collect",CallingConvention=CallingConvention.Cdecl)] private static extern void Collect();
    private sealed class Sink {
        internal int count,log; internal object? sender; internal GpioPin? pin;
        internal void OnPin(object source,PinValueChangedEventArgs args) { count++;log=log*10+(int)args.ChangeType;sender=source; }
        internal void Fail(object source,PinValueChangedEventArgs args) { throw new InvalidOperationException("pin callback"); }
        internal void Remove(object source,PinValueChangedEventArgs args) { count++;pin!.ValueChanged-=Remove; }
        internal void Close(object source,PinValueChangedEventArgs args) { count++;pin!.Dispose(); }
        internal void Tick(object? state){if(ReferenceEquals(this,state))count++;else throw new InvalidOperationException("Timer state lost.");}
    }
    public static int TimerSpans() {
        var sink=new Sink();
        using var timer=new System.Threading.Timer(sink.Tick,sink,new TimeSpan(29999),System.Threading.Timeout.InfiniteTimeSpan);
        Collect();Scheduler.RunOnce();Advance(19999);Scheduler.RunOnce();if(sink.count!=0)return 1;
        Advance(1);Scheduler.RunOnce();if(sink.count!=1)return 2;
        Advance(100000);Scheduler.RunOnce();if(sink.count!=1)return 3;
        timer.Change(TimeSpan.Zero,new TimeSpan(19999));Scheduler.RunOnce();if(sink.count!=2)return 4;
        Advance(35000);Scheduler.RunOnce();Scheduler.RunOnce();if(sink.count!=3)return 5;
        timer.Change(System.Threading.Timeout.InfiniteTimeSpan,TimeSpan.Zero);Advance(100000);Scheduler.RunOnce();if(sink.count!=3)return 6;
        timer.Change(new TimeSpan(-9999),TimeSpan.Zero);Collect();Scheduler.RunOnce();if(sink.count!=4)return 7;
        int errors=0;
        try{timer.Change(new TimeSpan(-20000),TimeSpan.Zero);}catch(ArgumentOutOfRangeException){errors++;}
        try{timer.Change(TimeSpan.Zero,new TimeSpan(((long)int.MaxValue+1)*10000));}catch(ArgumentOutOfRangeException){errors++;}
        try{new System.Threading.Timer(sink.Tick,sink,new TimeSpan(long.MaxValue),TimeSpan.Zero);}catch(ArgumentOutOfRangeException){errors++;}
        try{new System.Threading.Timer(null!,null,new TimeSpan(long.MaxValue),TimeSpan.Zero);}catch(ArgumentNullException){errors++;}
        if(errors!=4 || sink.count!=4)return 8;
        // Failed changes must retain the old schedule and leave timer capacity reusable.
        timer.Change(new TimeSpan(10000),TimeSpan.Zero);
        try{timer.Change(new TimeSpan(-20000),TimeSpan.Zero);}catch(ArgumentOutOfRangeException){}
        Advance(10000);Scheduler.RunOnce();if(sink.count!=5)return 9;
        using(var maximum=new System.Threading.Timer(sink.Tick,sink,new TimeSpan((long)int.MaxValue*10000+9999),TimeSpan.Zero)){}
        timer.Dispose();Collect();if(Scheduler.RunOnce()!=0)return 10;
        return 255;
    }
    public static int Events() {
        int flags=0;using var gpio=new GpioController();using var pin=gpio.OpenPin(2);var sink=new Sink();
        if(pin.DebounceTimeout==TimeSpan.Zero && (int)PinEventTypes.None==0)flags|=1;
        pin.ValueChanged+=sink.OnPin;pin.ValueChanged+=sink.OnPin;
        if(Mask(2)==3)flags|=2;Collect();Edge(2,1);if(sink.count==0)flags|=4;Scheduler.RunOnce();
        if(sink.count==2 && sink.log==11 && sink.sender==pin)flags|=8;
        pin.ValueChanged-=sink.OnPin;Edge(2,2);Scheduler.RunOnce();if(sink.count==3 && sink.log==112)flags|=16;
        pin.ValueChanged-=sink.OnPin;pin.ValueChanged-=sink.OnPin;if(Mask(2)==0)flags|=32;
        pin.ValueChanged+=null!;pin.ValueChanged-=null!;if(Mask(2)==0)flags|=64;
        Edge(2,1);if(Scheduler.RunOnce()==0 && sink.count==3)flags|=128;return flags;
    }
    public static int Debounce() {
        int flags=0;using var gpio=new GpioController();using var pin=gpio.OpenPin(3);var sink=new Sink();
        pin.DebounceTimeout=new TimeSpan(100);pin.ValueChanged+=sink.OnPin;
        Edge(3,1);Advance(99);Edge(3,2);Advance(1);Edge(3,2);Advance(99);Edge(3,1);Advance(1);Edge(3,1);
        // All edges are drained at the same scheduler time: arrival time is decisive.
        Advance(10000);Scheduler.RunOnce();if(sink.count==3 && sink.log==121)flags|=1;
        pin.DebounceTimeout=TimeSpan.Zero;Edge(3,2);Edge(3,1);Edge(3,2);Scheduler.RunOnce();if(sink.count==6)flags|=2;
        pin.DebounceTimeout=new TimeSpan(long.MaxValue);Edge(3,1);Advance(1);Edge(3,2);Scheduler.RunOnce();if(sink.count==7)flags|=4;
        try{pin.DebounceTimeout=new TimeSpan(-1);}catch(ArgumentOutOfRangeException e){if(e.ParamName=="value")flags|=8;}
        if(pin.DebounceTimeout.Ticks==long.MaxValue)flags|=16;
        pin.DebounceTimeout=new TimeSpan(10);Edge(3,2);Scheduler.RunOnce();if(sink.count==8)flags|=32;
        Advance(9);Edge(3,1);Scheduler.RunOnce();if(sink.count==8)flags|=64;
        Advance(1);Edge(3,1);Scheduler.RunOnce();if(sink.count==9)flags|=128;return flags;
    }
    public static int MixedAndPins() {
        int flags=0;using var gpio=new GpioController();using var pin=gpio.OpenPin(4);using var high=gpio.OpenPin(159);
        var raw=new Sink();var rising=new Sink();var second=new Sink();
        pin.DebounceTimeout=new TimeSpan(100);pin.ValueChanged+=raw.OnPin;
        gpio.RegisterCallbackForPinValueChangedEvent(4,PinEventTypes.Rising,rising.OnPin);
        high.ValueChanged+=second.OnPin;high.DebounceTimeout=new TimeSpan(200);
        Edge(4,1);Edge(159,1);Advance(50);Edge(4,2);Edge(159,2);Advance(50);Edge(4,1);Edge(159,1);Scheduler.RunOnce();
        if(raw.count==2 && rising.count==2 && second.count==1)flags|=1;
        if(raw.sender==pin && rising.sender==gpio && second.sender==high)flags|=2;
        pin.ValueChanged-=raw.OnPin;if(Mask(4)==1)flags|=4;
        Advance(100);Edge(4,2);Edge(4,1);Scheduler.RunOnce();if(rising.count==3 && raw.count==2)flags|=8;
        gpio.UnregisterCallbackForPinValueChangedEvent(4,rising.OnPin);if(Mask(4)==0)flags|=16;
        high.ValueChanged-=second.OnPin;if(Mask(159)==0)flags|=32;
        if(gpio.PinCount==160 && high.PinNumber==159)flags|=64;
        pin.ValueChanged+=raw.OnPin;pin.DebounceTimeout=new TimeSpan(1000);Edge(4,1);Scheduler.RunOnce();if(raw.count==3)flags|=128;return flags;
    }
    public static int Rollback() {
        int flags=0;using var gpio=new GpioController();using var pin=gpio.OpenPin(5);var sink=new Sink();
        FailIrq();try{pin.ValueChanged+=sink.OnPin;}catch(InvalidOperationException){flags|=1;}
        if(Mask(5)==0)flags|=2;pin.ValueChanged+=sink.OnPin;Edge(5,1);
        FailIrq();try{pin.ValueChanged-=sink.OnPin;}catch(InvalidOperationException){flags|=4;}
        Scheduler.RunOnce();if(sink.count==1 && Mask(5)==3)flags|=8;
        FailIrq();try{gpio.RegisterCallbackForPinValueChangedEvent(5,PinEventTypes.Rising,sink.OnPin);}catch(InvalidOperationException){flags|=16;}
        Edge(5,1);Scheduler.RunOnce();if(sink.count==2)flags|=32;
        pin.ValueChanged-=sink.OnPin;if(Mask(5)==0)flags|=64;
        pin.ValueChanged+=sink.OnPin;Edge(5,2);Scheduler.RunOnce();if(sink.count==3)flags|=128;return flags;
    }
    public static int Lifetime() {
        int flags=0;using var gpio=new GpioController();var pin=gpio.OpenPin(6);var sink=new Sink();pin.ValueChanged+=sink.OnPin;Edge(6,1);
        pin.Dispose();var next=gpio.OpenPin(6);next.ValueChanged+=sink.OnPin;Scheduler.RunOnce();if(sink.count==0)flags|=1;
        Edge(6,2);Collect();Scheduler.RunOnce();if(sink.count==1 && sink.sender==next)flags|=2;
        next.Dispose();if(Mask(6)==0)flags|=4;
        try{pin.ValueChanged+=sink.OnPin;}catch(InvalidOperationException){flags|=8;}
        try{pin.ValueChanged-=sink.OnPin;}catch(InvalidOperationException){flags|=16;}
        try{_=pin.DebounceTimeout;}catch(InvalidOperationException){flags|=32;}
        try{pin.DebounceTimeout=TimeSpan.Zero;}catch(InvalidOperationException){flags|=64;}
        pin.Dispose();next.Dispose();if(Scheduler.RunOnce()==0)flags|=128;return flags;
    }
    public static int ExceptionsAndReentry() {
        int flags=0;using var gpio=new GpioController();using var pin=gpio.OpenPin(7);var sink=new Sink{pin=pin};
        pin.ValueChanged+=sink.Fail;pin.ValueChanged+=sink.OnPin;Edge(7,1);
        try{Scheduler.RunOnce();}catch(InvalidOperationException e){if(e.Message=="pin callback")flags|=1;}
        if(sink.count==0)flags|=2;pin.ValueChanged-=sink.Fail;Edge(7,2);Scheduler.RunOnce();if(sink.count==1)flags|=4;
        pin.ValueChanged-=sink.OnPin;pin.ValueChanged+=sink.Remove;Edge(7,1);Edge(7,2);Scheduler.RunOnce();if(sink.count==2 && Mask(7)==0)flags|=8;
        pin.ValueChanged+=sink.Close;Edge(7,1);Edge(7,2);Scheduler.RunOnce();if(sink.count==3 && !gpio.IsPinOpen(7))flags|=16;
        using var fresh=gpio.OpenPin(7);fresh.ValueChanged+=sink.OnPin;Edge(7,1);Scheduler.RunOnce();if(sink.count==4)flags|=32;
        fresh.ValueChanged-=sink.OnPin;fresh.ValueChanged+=sink.Fail;fresh.DebounceTimeout=new TimeSpan(100);Edge(7,1);
        try{Scheduler.RunOnce();}catch(InvalidOperationException){flags|=64;}
        fresh.ValueChanged-=sink.Fail;fresh.ValueChanged+=sink.OnPin;Edge(7,2);Scheduler.RunOnce();if(sink.count==5)flags|=128;return flags;
    }
    public static int DebounceLimits() {
        int flags=0;Advance(1L<<40);using var gpio=new GpioController();using var pin=gpio.OpenPin(8);var raw=new Sink();
        pin.DebounceTimeout=new TimeSpan(1);pin.ValueChanged+=raw.OnPin;Edge(8,1);Edge(8,2);Advance(1);Edge(8,2);Advance(1);Edge(8,1);
        Scheduler.RunOnce();if(raw.count==3 && raw.log==121)flags|=1;
        pin.DebounceTimeout=new TimeSpan(100);int drops=Scheduler.DroppedGpioEvents;
        for(int i=0;i<40;i++){Advance(1);Edge(8,i%2==0?1:2);}Scheduler.RunOnce(64);
        if(raw.count==4 && Scheduler.DroppedGpioEvents==drops+8)flags|=2;
        Advance(100);Edge(8,2);Scheduler.RunOnce();if(raw.count==5)flags|=4;
        Edge(8,1);pin.ValueChanged-=raw.OnPin;pin.ValueChanged+=raw.OnPin;Scheduler.RunOnce();if(raw.count==5)flags|=8;
        Edge(8,1);Scheduler.RunOnce();if(raw.count==6)flags|=16;
        var controlled=new Sink();gpio.RegisterCallbackForPinValueChangedEvent(8,PinEventTypes.Rising,controlled.OnPin);pin.ValueChanged-=raw.OnPin;
        pin.DebounceTimeout=new TimeSpan(100);Edge(8,1);Advance(99);Edge(8,1);Advance(1);Edge(8,1);Scheduler.RunOnce();
        if(controlled.count==2 && controlled.sender==gpio && raw.count==6)flags|=32;
        gpio.UnregisterCallbackForPinValueChangedEvent(8,controlled.OnPin);if(Mask(8)==0)flags|=64;
        pin.DebounceTimeout=new TimeSpan(1);if(pin.DebounceTimeout.Ticks==1)flags|=128;return flags;
    }
}
