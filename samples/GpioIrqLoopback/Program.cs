using System;
using System.Device;
using System.Device.Gpio;
using NilFramework.Scheduling;
using NilFramework.Hardware;
namespace NilFramework.Samples.GpioIrqLoopback;

// Olimex external wire GPIO7 -> GPIO4. No SPI peripheral is opened.
public static class Program
{
 static GpioPin? input;static int changed,rising,falling,controllerRising,errors;
 static void Changed(object sender,PinValueChangedEventArgs e){
  if(sender!=input || e.PinNumber!=4)errors++;
  changed++;if(e.ChangeType==PinEventTypes.Rising)rising++;else if(e.ChangeType==PinEventTypes.Falling)falling++;else errors++;
 }
 static void ControllerChanged(object sender,PinValueChangedEventArgs e){if(e.PinNumber!=4 || e.ChangeType!=PinEventTypes.Rising)errors++;controllerRising++;}
 static void Wait(int ms){DelayHelper.DelayMicroseconds(ms*1000,true);}
 static void Pump(){Scheduler.RunOnce(64);}
 static void Edge(GpioPin output,bool high){output.Write(high);Wait(2);Pump();}
 static void Reset(){changed=rising=falling=controllerRising=errors=0;}
 public static int Main(int iteration){
  int checks=0;Reset();var gpio=new GpioController();
  try{
   using(var output=gpio.OpenPin(Pins.GPIO7,PinMode.Output)){
    output.Write(false);Wait(3);
    input=gpio.OpenPin(Pins.GPIO4,PinMode.InputPullDown);
    try{
     input.ValueChanged+=Changed;
     gpio.RegisterCallbackForPinValueChangedEvent(4,PinEventTypes.Rising,ControllerChanged);
     if(input.DebounceTimeout.Ticks==0)checks|=1;
     Edge(output,true);Edge(output,false);Edge(output,true);Edge(output,false);
     if(changed==4 && rising==2 && falling==2 && controllerRising==2 && errors==0)checks|=2;
     Reset();input.DebounceTimeout=TimeSpan.FromMilliseconds(200);
     if(input.DebounceTimeout.Ticks==200*TimeSpan.TicksPerMillisecond)checks|=4;
     Edge(output,true); // leading event accepted immediately
     output.Write(false);Wait(2);output.Write(true);Wait(2);output.Write(false);Wait(2);
     // Queue the bounce IRQs, then defer dispatch beyond the debounce window.
     // Filtering must use IRQ capture time, not the later delivery time.
     Wait(220);Pump();
     if(changed==1 && rising==1 && falling==0 && controllerRising==1 && errors==0)checks|=8;
     Edge(output,true);Wait(220);Edge(output,false);
     if(changed==3 && rising==2 && falling==1 && controllerRising==2 && errors==0)checks|=16;
     input.ValueChanged-=Changed;gpio.UnregisterCallbackForPinValueChangedEvent(4,ControllerChanged);
     Edge(output,true);Edge(output,false);
     if(changed==3 && controllerRising==2)checks|=32;
     input.DebounceTimeout=TimeSpan.Zero;input.ValueChanged+=Changed;
     output.Write(true);Wait(2); // queue an IRQ belonging to the old pin lifetime
     input.Dispose();input=gpio.OpenPin(Pins.GPIO4,PinMode.InputPullDown);input.ValueChanged+=Changed;Reset();Pump();
     if(changed==0)checks|=64;
     Edge(output,false);Edge(output,true);
     if(changed==2 && rising==1 && falling==1 && errors==0 && Scheduler.DroppedGpioEvents==0)checks|=128;
     input.ValueChanged-=Changed;output.Write(false);Wait(2);Pump();
    }finally{input?.Dispose();input=null;}
   }
  }finally{gpio.Dispose();}
  return checks;
 }
}
