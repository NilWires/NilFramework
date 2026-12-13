using System;
using System.Threading;
using System.Runtime.InteropServices;
using System.Device.Gpio;
using System.Device.I2c;
using NilFramework.Scheduling;
using Iot.Device.Button;
using Iot.Device.Ads1115;
namespace NilFramework.Compatibility.Models;
public static class EventCases {
    private delegate void Recursive(Recursive? nested);
    private sealed class RecursiveSink { internal int count; internal void Call(Recursive? value) { if(value!=null) count++; } }
    public static int RecursiveDelegate(int a,int b) { var s=new RecursiveSink(); Recursive callback=s.Call; callback(callback); return s.count; }

    [DllImport("nilframework",EntryPoint="model_advance",CallingConvention=CallingConvention.Cdecl)] private static extern void Advance(int us);
    [DllImport("nilframework",EntryPoint="model_edge",CallingConvention=CallingConvention.Cdecl)] private static extern void Edge(int pin,int edge);
    [DllImport("nilframework",EntryPoint="model_convert",CallingConvention=CallingConvention.Cdecl)] private static extern void Convert(int value);
    private sealed class Sink {
        internal int log,count; internal Ads1115? chip; internal Timer? timer;
        internal void One() { log=unchecked(log*10+1); count++; }
        internal void Two() { log=unchecked(log*10+2); count++; }
        internal void Fail() { throw new InvalidOperationException("callback"); }
        internal void Pin(object sender,PinValueChangedEventArgs e) { log=unchecked(log*10+(int)e.ChangeType); count++; }
        internal void Down(object sender,EventArgs e) { log=unchecked(log*10+1); }
        internal void Up(object sender,EventArgs e) { log=unchecked(log*10+2); }
        internal void Press(object sender,EventArgs e) { log=unchecked(log*10+3); }
        internal void Double(object sender,EventArgs e) { count++; }
        internal void Hold(object sender,ButtonHoldingEventArgs e) { log=unchecked(log*10+4+(int)e.HoldingState); }
        internal void Tick(object? state) { One(); }
        internal void Stop(object? state) { One(); timer!.Dispose(); }
        internal void Reenter(object? state) { try { Scheduler.RunOnce(); } catch(InvalidOperationException) { count++; } }
        internal void Ready() { log=chip!.ReadRaw(); count++; }
    }
    private sealed class Publisher { internal event Action? Changed; internal void Raise() { Changed?.Invoke(); } }
    public static int Events(int a,int b) {
        var p=new Publisher(); var sink=new Sink(); p.Changed+=sink.One; p.Changed+=sink.Two; p.Changed+=sink.One;
        p.Changed-=sink.One; p.Raise(); p.Changed-=sink.Two; p.Raise(); p.Changed-=sink.One; p.Raise(); return sink.log;
    }
    public static int EventException(int a,int b) {
        var p=new Publisher(); var sink=new Sink(); p.Changed+=sink.Fail; p.Changed+=sink.One;
        try { p.Raise(); } catch(InvalidOperationException) { p.Changed-=sink.Fail; p.Raise(); } return sink.log;
    }
    public static int DelegateList(int a,int b) {
        var s=new Sink(); Action pair=s.One; pair+=s.Two; Action all=pair+pair; all-=pair; all(); return all==pair && s.log==12 ? 1 : 0;
    }
    public static int GpioIrq(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); gpio.OpenPin(2); gpio.RegisterCallbackForPinValueChangedEvent(2,PinEventTypes.Rising|PinEventTypes.Falling,s.Pin);
        Edge(2,1); Edge(2,2); if(s.count!=0) return -1; Scheduler.RunOnce();
        gpio.UnregisterCallbackForPinValueChangedEvent(2,s.Pin); Edge(2,1); Scheduler.RunOnce(); return s.log;
    }
    public static int GpioStale(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); gpio.OpenPin(2); gpio.RegisterCallbackForPinValueChangedEvent(2,PinEventTypes.Rising,s.Pin); Edge(2,1);
        gpio.ClosePin(2); gpio.OpenPin(2); gpio.RegisterCallbackForPinValueChangedEvent(2,PinEventTypes.Rising,s.Pin); Scheduler.RunOnce(); return s.count;
    }
    public static int GpioOverflow(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); gpio.OpenPin(2); gpio.RegisterCallbackForPinValueChangedEvent(2,PinEventTypes.Rising,s.Pin);
        for(int i=0;i<40;i++) Edge(2,1); Scheduler.RunOnce(7); if(s.count!=7) return -1; Scheduler.RunOnce(64); return s.count*100+Scheduler.DroppedGpioEvents;
    }
    public static int TimerOnce(int a,int b) {
        var s=new Sink(); using var timer=new Timer(s.Tick,s,10,Timeout.Infinite); Scheduler.RunOnce(); Advance(9999); Scheduler.RunOnce(); if(s.count!=0) return -1;
        Advance(1); Scheduler.RunOnce(); Advance(100000); Scheduler.RunOnce(); return s.count;
    }
    public static int TimerPeriodic(int a,int b) {
        var s=new Sink(); using var timer=new Timer(s.Tick,null,0,10); Scheduler.RunOnce(); Advance(35000); Scheduler.RunOnce(); Scheduler.RunOnce();
        timer.Change(5,Timeout.Infinite); Advance(4999); Scheduler.RunOnce(); Advance(1); Scheduler.RunOnce(); return s.count;
    }
    public static int TimerCancel(int a,int b) { var s=new Sink(); var timer=new Timer(s.Tick,s,0,1); timer.Dispose(); Scheduler.RunOnce(); return s.count; }
    public static int TimerSelfDispose(int a,int b) { var s=new Sink(); s.timer=new Timer(s.Stop,s,0,1); Scheduler.RunOnce(); Advance(10000); Scheduler.RunOnce(); return s.count; }
    public static int Reentry(int a,int b) { var s=new Sink(); using var timer=new Timer(s.Reenter,s,0,-1); Scheduler.RunOnce(); return s.count; }
    public static int TimerCapacity(int a,int b) {
        var s=new Sink(); var timers=new Timer[16]; for(int i=0;i<16;i++) timers[i]=new Timer(s.Tick,s,-1,-1);
        int caught=0; try { _=new Timer(s.Tick,s,0,-1); } catch(InvalidOperationException) { caught++; }
        for(int i=0;i<16;i++) timers[i].Dispose();
        using var last=new Timer(s.Tick,s,0,-1); Scheduler.RunOnce(); return caught*10+s.count;
    }
    public static int TimerException(int a,int b) {
        var s=new Sink(); using var first=new Timer(ThrowTick,s,0,-1);
        try { Scheduler.RunOnce(); } catch(InvalidOperationException) { s.count++; }
        using var next=new Timer(s.Tick,s,0,-1); Scheduler.RunOnce(); return s.count;
    }
    private static void ThrowTick(object? state) { throw new InvalidOperationException("timer"); }
    public static int SchedulerFairness(int a,int b) {
        var s=new Sink(); var t=new Sink(); using var gpio=new GpioController(); gpio.OpenPin(2); gpio.RegisterCallbackForPinValueChangedEvent(2,PinEventTypes.Rising,s.Pin);
        using var timer=new Timer(t.Tick,t,0,1);
        for(int i=0;i<8;i++) { Edge(2,1); Advance(1000); Scheduler.RunOnce(1); }
        return s.count>0 && t.count>0 ? 1 : 0;
    }
    public static int TimerState(int a,int b) {
        var s=new Sink(); using var timer=new Timer(StateTick,s,0,-1); Scheduler.RunOnce(); return s.count;
    }
    private static void StateTick(object? state) { ((Sink)state!).One(); }
    public static int GpioException(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); gpio.OpenPin(2); gpio.RegisterCallbackForPinValueChangedEvent(2,PinEventTypes.Rising,ThrowPin); Edge(2,1);
        try { Scheduler.RunOnce(); } catch(InvalidOperationException) { s.count++; }
        gpio.UnregisterCallbackForPinValueChangedEvent(2,ThrowPin); gpio.RegisterCallbackForPinValueChangedEvent(2,PinEventTypes.Rising,s.Pin); Edge(2,1); Scheduler.RunOnce(); return s.count;
    }
    private static void ThrowPin(object sender,PinValueChangedEventArgs e) { throw new InvalidOperationException("pin"); }
    public static int GpioUnmatched(int a,int b) {
        var s=new Sink(); var other=new Sink(); using var gpio=new GpioController(); gpio.OpenPin(2); gpio.RegisterCallbackForPinValueChangedEvent(2,PinEventTypes.Rising,s.Pin); Edge(2,1);
        gpio.UnregisterCallbackForPinValueChangedEvent(2,other.Pin); Scheduler.RunOnce(); return s.count;
    }
    public static int ClockSeparation(int a,int b) {
        var s=new Sink(); long before=Scheduler.NowTicks; using var timer=new Timer(s.Tick,s,10,-1);
        Scheduler.SetUtcNow(new DateTime(123456789000L)); Advance(10000); Scheduler.RunOnce();
        return DateTime.UtcNow.Ticks==123456889000L && Scheduler.NowTicks-before==100000 && s.count==1 ? 1 : 0;
    }
    public static int ButtonPress(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); using var button=new GpioButton(2,gpio:gpio,shouldDispose:false);
        button.ButtonDown+=s.Down; button.ButtonUp+=s.Up; button.Press+=s.Press;
        Edge(2,2); Scheduler.RunOnce(); Edge(2,1); Scheduler.RunOnce(); return s.log;
    }
    public static int ButtonDouble(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); using var button=new GpioButton(2,gpio:gpio,shouldDispose:false); button.IsDoublePressEnabled=true; button.DoublePress+=s.Double;
        Edge(2,2); Scheduler.RunOnce(); Edge(2,1); Scheduler.RunOnce(); Advance(a==0 ? 1000000 : 1600000);
        Edge(2,2); Scheduler.RunOnce(); Edge(2,1); Scheduler.RunOnce(); return s.count;
    }
    public static int ButtonHolding(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); using var button=new GpioButton(2,gpio:gpio,shouldDispose:false); button.IsHoldingEnabled=true; button.Holding+=s.Hold;
        Edge(2,2); Scheduler.RunOnce(); Advance(2000000); Scheduler.RunOnce(); Edge(2,1); Scheduler.RunOnce(); return s.log;
    }
    public static int ButtonDebounce(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); using var button=new GpioButton(2,gpio:gpio,shouldDispose:false,debounceTime:TimeSpan.FromMilliseconds(10)); button.ButtonDown+=s.Down;
        Edge(2,2); Scheduler.RunOnce(); Edge(2,1); Scheduler.RunOnce(); Advance(1000); Edge(2,2); Scheduler.RunOnce(); Advance(10000); Edge(2,2); Scheduler.RunOnce(); return s.log;
    }
    public static int AdsReady(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); using var chip=new Ads1115(I2cDevice.Create(new I2cConnectionSettings(0,0x48)),gpio,17,false);
        s.chip=chip; chip.AlertReadyAsserted+=s.Ready; chip.EnableConversionReady(); Convert(a==0 ? -1234 : 12345); if(s.count!=0) return -1; Scheduler.RunOnce();
        chip.AlertReadyAsserted-=s.Ready; Convert(42); Scheduler.RunOnce(); return s.count==1 ? s.log : -2;
    }
    public static int AdsComparator(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); using var chip=new Ads1115(I2cDevice.Create(new I2cConnectionSettings(0,0x48)),gpio,17,false); s.chip=chip;
        chip.AlertReadyAsserted+=s.Ready; chip.EnableComparator((short)-100,(short)100,ComparatorMode.Traditional,ComparatorQueue.AssertAfterOne);
        Convert(50); Scheduler.RunOnce(); Convert(101); Scheduler.RunOnce(); Convert(102); Scheduler.RunOnce(); Convert(-101); Scheduler.RunOnce(); Convert(200); Scheduler.RunOnce(); return s.count*1000+s.log;
    }
    public static int ButtonDisposeHolding(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); var button=new GpioButton(2,gpio:gpio,shouldDispose:false); button.IsHoldingEnabled=true; button.Holding+=s.Hold;
        Edge(2,2); Scheduler.RunOnce(); button.Dispose(); Advance(3000000); Scheduler.RunOnce(); return s.log;
    }
    public static int AdsReadyHigh(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); using var chip=new Ads1115(I2cDevice.Create(new I2cConnectionSettings(0,0x48)),gpio,17,false); s.chip=chip;
        chip.ComparatorPolarity=ComparatorPolarity.High; chip.AlertReadyAsserted+=s.Ready; chip.EnableConversionReady(); Convert(256); Scheduler.RunOnce(); return s.count*1000+s.log;
    }
    public static int AdsWindowQueue(int a,int b) {
        var s=new Sink(); using var gpio=new GpioController(); using var chip=new Ads1115(I2cDevice.Create(new I2cConnectionSettings(0,0x48)),gpio,17,false); s.chip=chip;
        chip.AlertReadyAsserted+=s.Ready; chip.EnableComparator((short)-100,(short)100,ComparatorMode.Window,ComparatorQueue.AssertAfterTwo);
        Convert(-101); Scheduler.RunOnce(); if(s.count!=0) return -1; Convert(-102); Scheduler.RunOnce(); Convert(0); Scheduler.RunOnce(); Convert(101); Scheduler.RunOnce(); Convert(102); Scheduler.RunOnce(); return s.count*1000+s.log;
    }

}
