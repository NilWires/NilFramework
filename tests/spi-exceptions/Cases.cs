using System;
using System.Device.Gpio;
using System.Device.Spi;
public static class SpiExceptionCases
{
    public static int Run(){
        for(int cycle=0;cycle<4;cycle++){
            using(var first=SpiDevice.Create(new SpiConnectionSettings(0,17){ClockFrequency=1000000})){
                bool duplicate=false;
                try{using var second=SpiDevice.Create(new SpiConnectionSettings(0,17){ClockFrequency=2000000,Mode=SpiMode.Mode3});}
                catch(SpiDeviceAlreadyInUseException error){GC.Collect();duplicate=error.ToString()==error.Message && error.StackTrace!=null && error.StackTrace.Contains("SpiDevice");}
                if(!duplicate)return 1;
                using var controller=new GpioController();using var pin=controller.OpenPin(20,PinMode.Output);
                try{using var conflict=SpiDevice.Create(new SpiConnectionSettings(0,20));return 2;}
                catch(SpiDeviceAlreadyInUseException){return 3;}
                catch(InvalidOperationException){}
                if(first.ConnectionSettings.ChipSelectLine!=17)return 4;
            }
            using(var reopened=SpiDevice.Create(new SpiConnectionSettings(0,17))){GC.Collect();}
        }
        return 255;
    }
}
