using System;using Modern=System.Device.Gpio;
namespace Windows.Devices.Gpio;
public enum GpioPinValue {Low=0,High=1}
public enum GpioPinEdge {FallingEdge=0,RisingEdge=1}
public enum GpioPinDriveMode {Input=0,InputPullDown=1,InputPullUp=2,Output=3,OutputOpenDrain=4,OutputOpenDrainPullUp=5,OutputOpenSource=6,OutputOpenSourcePullDown=7}
public enum GpioSharingMode {Exclusive=0,SharedReadOnly=1}
public enum GpioOpenStatus {MuxingConflict=0,PinOpened=1,PinUnavailable=2,SharingViolation=3,UnknownError=4}
public sealed class GpioPinValueChangedEventArgs {public GpioPinValueChangedEventArgs(GpioPinEdge edge){Edge=edge;}public GpioPinEdge Edge {get;}}
public delegate void GpioPinValueChangedEventHandler(object sender,GpioPinValueChangedEventArgs e);
public sealed class GpioController {
 private static GpioController instance;private readonly Modern.GpioController controller;
 private GpioController(){controller=new Modern.GpioController();}
 public static GpioController GetDefault(){if(instance==null)instance=new GpioController();return instance;}
 public int PinCount=>controller.PinCount;
 public GpioPin OpenPin(int pinNumber)=>OpenPin(pinNumber,GpioSharingMode.Exclusive);
 public GpioPin OpenPin(int pinNumber,GpioSharingMode sharingMode){if(sharingMode==GpioSharingMode.SharedReadOnly)throw new NotSupportedException("Shared read-only GPIO leases are outside this facade.");if(sharingMode!=GpioSharingMode.Exclusive)throw new ArgumentOutOfRangeException(nameof(sharingMode));var pin=new GpioPin(pinNumber);pin.Attach(controller.OpenPin(pinNumber));return pin;}
 public bool TryOpenPin(int pinNumber,GpioSharingMode sharingMode,out GpioPin pin,out GpioOpenStatus openStatus){pin=null;try{pin=OpenPin(pinNumber,sharingMode);openStatus=GpioOpenStatus.PinOpened;return true;}catch(ArgumentException){openStatus=GpioOpenStatus.PinUnavailable;return false;}catch(InvalidOperationException){openStatus=controller.IsPinOpen(pinNumber)?GpioOpenStatus.SharingViolation:GpioOpenStatus.MuxingConflict;return false;}}
}
public sealed class GpioPin : IDisposable {
 private Modern.GpioPin pin;private GpioPinValueChangedEventHandler handlers;private Modern.PinValueChangedEventHandler forward;private bool counterOwned;private Action counterRecovery;
 internal GpioPin(int number){PinNumber=number;}internal void Attach(Modern.GpioPin value){pin=value;}
 private void Alive(){if(pin==null)throw new ObjectDisposedException(nameof(GpioPin));if(counterRecovery!=null){counterRecovery();counterRecovery=null;}}
 private void Unborrowed(){Alive();if(counterOwned)throw new InvalidOperationException("An active counter owns this GPIO input lease.");}
 internal void AcquireCounter(){Unborrowed();if((int)pin.GetPinMode()>2 || handlers!=null)throw new InvalidOperationException("Counters require an input GPIO without managed IRQ handlers.");counterOwned=true;}
 internal void CounterFailed(Action recovery){counterOwned=false;counterRecovery=recovery;}
 internal void CounterReleased(){counterOwned=false;}
 public int PinNumber {get;}public GpioSharingMode SharingMode=>GpioSharingMode.Exclusive;
 public TimeSpan DebounceTimeout {get{Alive();return pin.DebounceTimeout;}set{Alive();pin.DebounceTimeout=value;}}
 public GpioPinDriveMode GetDriveMode(){Alive();return (GpioPinDriveMode)pin.GetPinMode();}
 public bool IsDriveModeSupported(GpioPinDriveMode driveMode){Alive();return pin.IsPinModeSupported((Modern.PinMode)driveMode);}
 public void SetDriveMode(GpioPinDriveMode value){Unborrowed();pin.SetPinMode((Modern.PinMode)value);}
 public GpioPinValue Read(){Alive();return (GpioPinValue)(int)pin.Read();}
 public void Write(GpioPinValue value){Unborrowed();if((uint)value>1)throw new ArgumentOutOfRangeException(nameof(value));pin.Write((int)value);}
 public void Toggle(){Unborrowed();pin.Toggle();}
 private void Changed(object sender,Modern.PinValueChangedEventArgs e){var callback=handlers;if(callback!=null)callback(this,new GpioPinValueChangedEventArgs(e.ChangeType==Modern.PinEventTypes.Rising?GpioPinEdge.RisingEdge:GpioPinEdge.FallingEdge));}
 public event GpioPinValueChangedEventHandler ValueChanged {add{Unborrowed();if(value==null)return;var next=(GpioPinValueChangedEventHandler)Delegate.Combine(handlers,value);if(handlers==null){if(forward==null)forward=Changed;pin.ValueChanged+=forward;}handlers=next;}remove{Alive();if(value==null)return;var next=(GpioPinValueChangedEventHandler)Delegate.Remove(handlers,value);if(handlers!=null && next==null)pin.ValueChanged-=forward;handlers=next;}}
 public void Dispose(){if(pin==null)return;Unborrowed();pin.Dispose();pin=null;handlers=null;forward=null;}
}
