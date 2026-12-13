using System;
using System.Runtime.CompilerServices;

namespace System.Device.Gpio;

public enum PinEventTypes { None=0, Rising=1, Falling=2 }
public sealed class PinValueChangedEventArgs : EventArgs { public PinEventTypes ChangeType { get; } public int PinNumber { get; } public PinValueChangedEventArgs(PinEventTypes changeType,int pinNumber) { ChangeType=changeType; PinNumber=pinNumber; } }
public delegate void PinChangeEventHandler(object sender,PinValueChangedEventArgs args);
public delegate void PinValueChangedEventHandler(object sender,PinValueChangedEventArgs e);

public enum PinNumberingScheme { Logical=0, Board=1 }

public enum PinMode { Input=0, InputPullDown=1, InputPullUp=2, Output=3, OutputOpenDrain=4, OutputOpenDrainPullUp=5, OutputOpenSource=6, OutputOpenSourcePullDown=7 }

public readonly struct PinValue
{
    private readonly int value;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private PinValue(int value) { this.value = value == 0 ? 0 : 1; }
    public static PinValue Low => new PinValue(0);
    public static PinValue High => new PinValue(1);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator PinValue(int value) => new PinValue(value);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator PinValue(bool value) => new PinValue(value ? 1 : 0);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static explicit operator int(PinValue value) => value.value;
    public static explicit operator byte(PinValue value) => (byte)value.value;
    public static explicit operator bool(PinValue value) => value.value != 0;
    public bool Equals(PinValue other) => value == other.value;
    public override bool Equals(object? other) => other is PinValue pin && Equals(pin);
    public override int GetHashCode() => value;
    public override string ToString() => value==0 ? "Low" : "High";
    public static bool operator ==(PinValue left,PinValue right) => left.value==right.value;
    public static bool operator !=(PinValue left,PinValue right) => left.value!=right.value;
}

internal static partial class GpioNative
{

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Check(int status) { if (status < 0) ThrowAdapterFailure(); }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowAdapterFailure() => throw new InvalidOperationException("GPIO adapter failed.");
}

public sealed class GpioController : IDisposable
{
    private readonly GpioPin?[] pins;
    private bool disposed;
    public GpioController() : this(PinNumberingScheme.Logical) { }
    public GpioController(PinNumberingScheme numberingScheme)
    {
        if((uint)numberingScheme>1)throw new ArgumentOutOfRangeException(nameof(numberingScheme));
        if(numberingScheme!=PinNumberingScheme.Logical)throw new NotSupportedException("Physical header numbering requires a board-specific mapping.");
        int count=GpioNative.Count();GpioNative.Check(count);pins=new GpioPin?[count];
    }
    public PinNumberingScheme NumberingScheme=>PinNumberingScheme.Logical;
    public void RegisterCallbackForPinValueChangedEvent(int pinNumber,PinEventTypes eventTypes,PinChangeEventHandler callback) { Get(pinNumber).Register(eventTypes,callback); }
    public void UnregisterCallbackForPinValueChangedEvent(int pinNumber,PinChangeEventHandler callback) { Validate(pinNumber); if(callback==null) throw new ArgumentNullException("callback"); var pin=pins[pinNumber]; if(pin!=null) pin.Unregister(callback); }
    public int PinCount => pins.Length;
    private void Validate(int pin) { if (disposed) throw new InvalidOperationException("GPIO controller is disposed."); if (pin < 0 || pin >= pins.Length) throw new ArgumentOutOfRangeException("pinNumber"); }
    public bool IsPinOpen(int pinNumber) { Validate(pinNumber); return pins[pinNumber] != null; }
    public bool IsPinModeSupported(int pinNumber,PinMode mode) { Validate(pinNumber); return GpioNative.Supported(pinNumber,(int)mode)>0; }
    public GpioPin OpenPin(int pinNumber) => OpenPin(pinNumber,PinMode.Input);
    public GpioPin OpenPin(int pinNumber,PinMode mode)
    {
        Validate(pinNumber);
        if (pins[pinNumber] != null) throw new InvalidOperationException("GPIO pin is already open.");
        if (!IsPinModeSupported(pinNumber,mode)) throw new ArgumentException("Unsupported GPIO mode.","mode");
        // Allocate before acquiring the native resource: OOM cannot leak an open pin.
        var pin = new GpioPin(this,pinNumber,mode);
        GpioNative.Check(GpioNative.Open(pinNumber,(int)mode)); pins[pinNumber] = pin; return pin;
    }
    internal void Forget(int pin) { pins[pin] = null; }
    public void ClosePin(int pinNumber) { Validate(pinNumber); GpioPin? pin = pins[pinNumber]; if (pin != null) pin.Dispose(); }
    private GpioPin Get(int pin) { Validate(pin); return pins[pin] ?? throw new InvalidOperationException("GPIO pin is closed."); }
    public PinValue Read(int pinNumber) => Get(pinNumber).Read();
    public void Write(int pinNumber,PinValue value) => Get(pinNumber).Write(value);
    public void SetPinMode(int pinNumber,PinMode mode) => Get(pinNumber).SetPinMode(mode);
    public PinMode GetPinMode(int pinNumber) => Get(pinNumber).GetPinMode();
    public void Dispose() { if (disposed) return; for (int i=0;i<pins.Length;i++) { GpioPin? pin=pins[i]; if (pin != null) pin.Dispose(); } disposed=true; }
}

public sealed class GpioPin : IDisposable
{
    private static int ListenerCount() { int count=GpioNative.Count(); GpioNative.Check(count); return count; }
    private static readonly GpioPin?[] listeners=new GpioPin?[ListenerCount()];
    private PinChangeEventHandler? rising,falling;
    private PinValueChangedEventHandler? changed;
    private long debounceTicks,lastEventTicks;
    private bool hasLastEvent;
    private int generation;
    private int Configure(PinChangeEventHandler? nextR,PinChangeEventHandler? nextF,PinValueChangedEventHandler? nextChanged) {
        int mask=nextChanged!=null ? 3 : (nextR!=null ? 1 : 0)|(nextF!=null ? 2 : 0);
        int token=GpioNative.Irq(pin,mask); GpioNative.Check(token); return token;
    }
    private void Commit(PinChangeEventHandler? nextR,PinChangeEventHandler? nextF,PinValueChangedEventHandler? nextChanged,int token) {
        rising=nextR; falling=nextF; changed=nextChanged; generation=token; hasLastEvent=false;
        listeners[pin]=nextR!=null || nextF!=null || nextChanged!=null ? this : null;
    }
    public event PinValueChangedEventHandler ValueChanged {
        add { Validate(); var next=changed+value; if(next==changed)return; int token=Configure(rising,falling,next); Commit(rising,falling,next,token); }
        remove { Validate(); var next=changed-value; if(next==changed)return; int token=Configure(rising,falling,next); Commit(rising,falling,next,token); }
    }
    public TimeSpan DebounceTimeout {
        get { Validate(); return new TimeSpan(debounceTicks); }
        set { Validate(); if(value.Ticks<0)throw new ArgumentOutOfRangeException("value"); debounceTicks=value.Ticks; hasLastEvent=false; }
    }
    internal void Register(PinEventTypes events,PinChangeEventHandler callback) {
        Validate(); if(callback==null) throw new ArgumentNullException("callback");
        if((int)events<1 || (int)events>3) throw new ArgumentOutOfRangeException("eventTypes");
        var nextR=((int)events&1)!=0 ? rising+callback : rising;
        var nextF=((int)events&2)!=0 ? falling+callback : falling;
        int token=Configure(nextR,nextF,changed); Commit(nextR,nextF,changed,token);
    }
    internal void Unregister(PinChangeEventHandler callback) {
        Validate(); var nextR=rising-callback; var nextF=falling-callback;
        if(nextR==rising && nextF==falling) return;
        int token=Configure(nextR,nextF,changed); Commit(nextR,nextF,changed,token);
    }
    internal static void Dispatch(int pin,int edge,int token,long timestamp) {
        if(pin<0 || pin>=listeners.Length || (edge!=1 && edge!=2) || timestamp<0) return;
        var listener=listeners[pin]; if(listener==null || listener.disposed || listener.generation!=token) return;
        var callback=edge==1 ? listener.rising : listener.falling;
        var raw=listener.changed;
        if(raw==null && callback==null)return;
        // Leading-edge holdoff uses capture time, never the scheduler delivery time.
        if(listener.hasLastEvent && timestamp>=listener.lastEventTicks && timestamp-listener.lastEventTicks<listener.debounceTicks)return;
        listener.lastEventTicks=timestamp; listener.hasLastEvent=true;
        var args=new PinValueChangedEventArgs((PinEventTypes)edge,pin);
        if(raw!=null)raw(listener,args);
        if(callback!=null)callback(listener.owner,args);
    }
    private readonly GpioController owner;
    private readonly int pin;
    private PinMode mode;
    private bool disposed;
    internal GpioPin(GpioController owner,int pin,PinMode mode) { this.owner=owner; this.pin=pin; this.mode=mode; }
    public int PinNumber => pin;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Validate() { if (disposed) ThrowDisposed(); }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowDisposed() => throw new InvalidOperationException("GPIO pin is disposed.");
    public bool IsPinModeSupported(PinMode pinMode) { Validate(); return owner.IsPinModeSupported(pin,pinMode); }
    public PinMode GetPinMode() { Validate(); return mode; }
    public void SetPinMode(PinMode value) { Validate(); if (!IsPinModeSupported(value)) throw new ArgumentException("Unsupported GPIO mode.","value"); GpioNative.Check(GpioNative.Mode(pin,(int)value)); mode=value; }
    public PinValue Read() { Validate(); int value=GpioNative.Read(pin); GpioNative.Check(value); return value; }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(PinValue value) { Validate(); GpioNative.Check(GpioNative.Write(pin,(int)value)); }
    public void Toggle() { Validate(); Write((int)Read()==0 ? PinValue.High : PinValue.Low); }
    public void Dispose() { if (disposed) return; GpioNative.Check(GpioNative.Close(pin)); disposed=true; rising=null; falling=null; changed=null; listeners[pin]=null; owner.Forget(pin); }
}
