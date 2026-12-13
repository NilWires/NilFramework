using System;
using System.Device.Adc;
using System.Device.Pwm;
using System.Device.Gpio;
using System.Runtime.InteropServices;
namespace AnalogTests;
public static class Cases {
    public static int LegacyPwm(){
        var controller=Windows.Devices.Pwm.PwmController.GetDefault();if(controller==null || controller.PinCount<2 || controller.ActualFrequency!=0 && controller.ActualFrequency<1)return 1;
        string id=Windows.Devices.Pwm.PwmController.GetDeviceSelector().Split(new[]{','})[0];if(!ReferenceEquals(controller,Windows.Devices.Pwm.PwmController.FromId(id)))return 2;
        using(var gpio=new GpioController()){using var held=gpio.OpenPin(2,PinMode.Output);held.Write(1);double frequency=controller.SetDesiredFrequency(1234);if(frequency<1233 || frequency>1235 || held.Read()!=(PinValue)1)return 3;try{controller.OpenPin(2);return 4;}catch(InvalidOperationException){}if(held.Read()!=(PinValue)1)return 5;}
        var first=controller.OpenPin(2);try{using(var second=controller.OpenPin(3)){if(!ReferenceEquals(first.Controller,controller) || first.IsStarted)return 6;first.SetActiveDutyCyclePercentage(0.25);second.SetActiveDutyCyclePercentage(0.75);first.Start();second.Start();GC.Collect();if(!first.IsStarted || first.GetActiveDutyCyclePercentage()!=0.25)return 7;try{controller.SetDesiredFrequency(777);return 8;}catch(InvalidOperationException){}if(controller.SetDesiredFrequency(1234)!=controller.ActualFrequency)return 9;first.Stop();second.Stop();try{first.Polarity=Windows.Devices.Pwm.PwmPulsePolarity.ActiveLow;return 10;}catch(NotSupportedException){}if(first.Polarity!=Windows.Devices.Pwm.PwmPulsePolarity.ActiveHigh)return 11;}}
        finally{first.Dispose();}first.Dispose();try{first.Start();return 12;}catch(ObjectDisposedException){}controller.SetDesiredFrequency(1000);using(var again=controller.OpenPin(2)){again.Start();again.Stop();}return 255;
    }
    public static int LegacyPwmErrors(){var controller=Windows.Devices.Pwm.PwmController.GetDefault();try{controller.SetDesiredFrequency(double.NaN);return 1;}catch(ArgumentOutOfRangeException){}try{controller.SetDesiredFrequency(double.PositiveInfinity);return 2;}catch(ArgumentOutOfRangeException){}try{Windows.Devices.Pwm.PwmController.FromId("PWM-1");return 3;}catch(ArgumentException){}controller.SetDesiredFrequency(1000);try{controller.OpenPin(4);return 4;}catch(InvalidOperationException){}using(var pin=controller.OpenPin(2)){try{pin.SetActiveDutyCyclePercentage(-1);return 5;}catch(ArgumentOutOfRangeException){}if(pin.GetActiveDutyCyclePercentage()!=0)return 6;try{pin.Polarity=(Windows.Devices.Pwm.PwmPulsePolarity)2;return 7;}catch(ArgumentOutOfRangeException){}}if(Platform()!=0){double before=controller.ActualFrequency;Fault(5);try{controller.SetDesiredFrequency(1100);return 8;}catch(InvalidOperationException){}if(controller.ActualFrequency!=before)return 9;controller.SetDesiredFrequency(1000);var retry=controller.OpenPin(2);retry.Start();Fault(9);try{retry.Dispose();return 10;}catch(InvalidOperationException){}retry.Dispose();}return 255;}
    public static int SpiInfo(){
        int platform=Platform(),bus=platform==0?1:0;
        var info=System.Device.Spi.SpiDevice.GetBusInfo(bus);GC.Collect();
        int minimum=platform==0?125000000/(254*256):platform==1?80000000/(16*64):16000000/256;
        int maximum=platform==0?62500000:platform==1?80000000:8000000;
        if(info.MinClockFrequency!=minimum || info.MaxClockFrequency!=maximum)return 1;
        using(var gpio=new GpioController()){using var pin=gpio.OpenPin(2,PinMode.Output);if(System.Device.Spi.SpiDevice.GetBusInfo(bus).MaxClockFrequency!=maximum)return 2;}
        try{System.Device.Spi.SpiDevice.GetBusInfo(-1);return 3;}catch(ArgumentOutOfRangeException){}
        try{System.Device.Spi.SpiDevice.GetBusInfo(100);return 4;}catch(ArgumentOutOfRangeException){}
        return 255;
    }
#if NILFRAMEWORK_ESP32
    public static int Routing(){
        int checks=0;
        if(nanoFramework.Hardware.Esp32.Configuration.GetFunctionPin(nanoFramework.Hardware.Esp32.DeviceFunction.PWM1)==2 && nanoFramework.Hardware.Esp32.Configuration.GetFunctionPin(nanoFramework.Hardware.Esp32.DeviceFunction.I2C1_DATA)== -1)checks|=1;
        nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(6,nanoFramework.Hardware.Esp32.DeviceFunction.PWM1);
        if(nanoFramework.Hardware.Esp32.Configuration.GetFunctionPin(nanoFramework.Hardware.Esp32.DeviceFunction.PWM1)==6)checks|=2;
        using(var pwm=PwmChannel.Create(0,0,1000)){
            pwm.Start();GC.Collect();
            try{nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(7,nanoFramework.Hardware.Esp32.DeviceFunction.PWM1);}catch(InvalidOperationException){checks|=4;}
            using(var gpio=new GpioController())try{gpio.OpenPin(6,PinMode.Output);}catch(InvalidOperationException){checks|=8;}
        }
        nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(7,nanoFramework.Hardware.Esp32.DeviceFunction.PWM1);
        if(nanoFramework.Hardware.Esp32.Configuration.GetFunctionPin(nanoFramework.Hardware.Esp32.DeviceFunction.PWM1)==7)checks|=16;
        try{nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(3,nanoFramework.Hardware.Esp32.DeviceFunction.PWM1);}catch(InvalidOperationException){if(nanoFramework.Hardware.Esp32.Configuration.GetFunctionPin(nanoFramework.Hardware.Esp32.DeviceFunction.PWM1)==7)checks|=32;}
        nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(18,nanoFramework.Hardware.Esp32.DeviceFunction.I2C1_DATA);
        nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(19,nanoFramework.Hardware.Esp32.DeviceFunction.I2C1_CLOCK);
        using(var bus=System.Device.I2c.I2cDevice.Create(new System.Device.I2c.I2cConnectionSettings(1,0x40))){
            try{nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(20,nanoFramework.Hardware.Esp32.DeviceFunction.I2C1_CLOCK);}catch(InvalidOperationException){checks|=64;}
        }
        try{nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(2,nanoFramework.Hardware.Esp32.DeviceFunction.COM1_TX);}catch(NotSupportedException){checks|=128;}
        nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(20,nanoFramework.Hardware.Esp32.DeviceFunction.SPI1_CLOCK);
        nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(21,nanoFramework.Hardware.Esp32.DeviceFunction.SPI1_MOSI);
        nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(22,nanoFramework.Hardware.Esp32.DeviceFunction.SPI1_MISO);
        if(System.Device.Spi.SpiDevice.GetBusInfo(1).MaxClockFrequency!=80000000)return -6;
        using(var spi=System.Device.Spi.SpiDevice.Create(new System.Device.Spi.SpiConnectionSettings(1))){
            try{nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(23,nanoFramework.Hardware.Esp32.DeviceFunction.SPI1_CLOCK);return -1;}catch(InvalidOperationException){}
        }
        try{nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(19,nanoFramework.Hardware.Esp32.DeviceFunction.SPI1_CLOCK);return -2;}catch(InvalidOperationException){}
        if(nanoFramework.Hardware.Esp32.Configuration.GetFunctionPin(nanoFramework.Hardware.Esp32.DeviceFunction.SPI1_CLOCK)!=20)return -3;
        try{nanoFramework.Hardware.Esp32.Configuration.SetPinFunction(100,nanoFramework.Hardware.Esp32.DeviceFunction.PWM1);return -4;}catch(ArgumentException){}
        if(nanoFramework.Hardware.Esp32.Configuration.GetFunctionPin(nanoFramework.Hardware.Esp32.DeviceFunction.ADC1_CH0)!=0)return -5;
        return checks;
    }
#endif
    public static int SampleProgram()=>NilFramework.Samples.AnalogControl.Program.Run();
    [DllImport("nilframework",EntryPoint="model_sample",CallingConvention=CallingConvention.Cdecl)] private static extern void Sample(int value);
    [DllImport("nilframework",EntryPoint="model_pin",CallingConvention=CallingConvention.Cdecl)] private static extern int Pin(int index);
    [DllImport("nilframework",EntryPoint="model_chip",CallingConvention=CallingConvention.Cdecl)] private static extern int Chip();
    [DllImport("nilframework",EntryPoint="model_collect",CallingConvention=CallingConvention.Cdecl)] private static extern void Collect();
    [DllImport("nilframework",EntryPoint="model_fault",CallingConvention=CallingConvention.Cdecl)] private static extern void Fault(int id);
    [DllImport("nilframework",EntryPoint="model_platform",CallingConvention=CallingConvention.Cdecl)] private static extern int Platform();
    public static int Failures(){
        int flags=0,platform=Platform();var adc=new AdcController();var channel=adc.OpenChannel(0);
        Fault(3);if(platform==2)Fault(4);
        try{channel.ReadValue();}catch(InvalidOperationException){flags|=1;}
        if(platform!=0)Fault(4);
        try{channel.Dispose();}catch(InvalidOperationException){flags|=2;}
        Sample(1024);channel.Dispose();channel.Dispose();flags|=4;
        try{channel.ReadValue();}catch(InvalidOperationException){flags|=8;}
        using(var next=adc.OpenChannel(0)){if(next.ReadValue()==1024)flags|=16;}
        var pwm=PwmChannel.CreateFromPin(2,1000);
        if(platform==0){try{pwm.Frequency=int.MaxValue;}catch(InvalidOperationException){flags|=32;}}
        else{Fault(8);try{pwm.Start();}catch(InvalidOperationException){flags|=32;}}
        pwm.Dispose();var healthy=PwmChannel.CreateFromPin(2,1000);healthy.Start();
        if(platform==0){try{healthy.DutyCycle=double.NaN;}catch(ArgumentOutOfRangeException){flags|=64;}}
        else{Fault(9);try{healthy.Dispose();}catch(InvalidOperationException){flags|=64;}}
        healthy.Dispose();using(var next=PwmChannel.CreateFromPin(2,1000)){next.Start();Collect();flags|=128;}return flags;
    }
    public static int AdcRead(){int flags=0;var adc=new AdcController();AdcControllerBase parent=adc;
        if(parent.ChannelCount==2&&adc.ResolutionInBits==12&&adc.MinValue==0&&adc.MaxValue==4095)flags|=1;
        using var channel=parent.OpenChannel(0);AdcChannelBase baseChannel=channel;
        if(baseChannel.Controller==adc)flags|=2;Sample(0);if(channel.ReadValue()==0&&channel.ReadRatio()==0)flags|=4;
        Sample(4095);if(baseChannel.ReadValue()==4095&&baseChannel.ReadRatio()==1)flags|=8;
        Sample(2048);Collect();double ratio=channel.ReadRatio();if(channel.ReadValue()==2048&&ratio>0.5001&&ratio<0.5002)flags|=16;
        using var other=adc.OpenChannel(1);if(other.ReadValue()==2048)flags|=32;
        Sample(5000);try{channel.ReadValue();}catch(InvalidOperationException){flags|=64;}
        Sample(1);if(channel.ReadValue()==1)flags|=128;return flags;
    }
    public static int AdcOwnership(){int flags=0;var adc=new AdcController();using var gpio=new GpioController();
        if(adc.IsChannelModeSupported(AdcChannelMode.SingleEnded)&&!adc.IsChannelModeSupported(AdcChannelMode.Differential))flags|=1;
        try{adc.ChannelMode=AdcChannelMode.Differential;}catch(NotSupportedException){if(adc.ChannelMode==AdcChannelMode.SingleEnded)flags|=2;}
        try{adc.OpenChannel(-1);}catch(ArgumentOutOfRangeException e){if(e.ParamName=="channelNumber")flags|=4;}
        try{adc.OpenChannel(2);}catch(ArgumentOutOfRangeException){flags|=8;}
        var channel=adc.OpenChannel(0);try{adc.OpenChannel(0);}catch(InvalidOperationException){flags|=16;}
        try{gpio.OpenPin(Pin(0));}catch(InvalidOperationException){flags|=32;}channel.Dispose();channel.Dispose();
        try{channel.ReadRatio();}catch(InvalidOperationException){flags|=64;}
        using(var pin=gpio.OpenPin(Pin(0))){try{adc.OpenChannel(0);}catch(InvalidOperationException){flags|=128;}}return flags;
    }
    public static int PwmLifecycle(){int flags=0;using var gpio=new GpioController();var pwm=PwmChannel.Create(Chip(),0,1000,0.25);
        if(pwm.Frequency>=999&&pwm.Frequency<=1001&&pwm.DutyCycle==0.25)flags|=1;
        pwm.Start();pwm.Start();pwm.DutyCycle=0;pwm.DutyCycle=1;if(pwm.DutyCycle==1)flags|=2;
        pwm.Stop();pwm.Stop();pwm.DutyCycle=0.123456;if(pwm.DutyCycle==0.1234)flags|=4;
        pwm.Frequency=500;pwm.Start();Collect();if(pwm.Frequency>=499&&pwm.Frequency<=501)flags|=8;
        try{gpio.OpenPin(2);}catch(InvalidOperationException){flags|=16;}
        pwm.Dispose();pwm.Dispose();using(var pin=gpio.OpenPin(2)){flags|=32;}
        try{pwm.Start();}catch(InvalidOperationException){flags|=64;}
        using(var again=PwmChannel.CreateFromPin(2,1000,0.5)){again.Start();flags|=128;}return flags;
    }
    public static int PwmShared(){int flags=0;using var first=PwmChannel.CreateFromPin(2,1000,0.25);var other=PwmChannel.CreateFromPin(3,1000,0.75);
        first.Start();other.Start();if(first.Frequency==other.Frequency)flags|=1;
        try{first.Frequency=500;}catch(InvalidOperationException){if(first.Frequency>=999)flags|=2;}
        first.Frequency=1000;other.DutyCycle=0.5;if(other.DutyCycle==0.5)flags|=4;
        first.Stop();other.DutyCycle=1;if(other.DutyCycle==1)flags|=8;
        try{PwmChannel.CreateFromPin(2,1000);}catch(InvalidOperationException){flags|=16;}
        other.Dispose();first.Frequency=500;first.Start();if(first.Frequency>=499&&first.Frequency<=501)flags|=32;
        try{PwmChannel.CreateFromPin(3,1000);}catch(InvalidOperationException){flags|=64;}
        using(var again=PwmChannel.CreateFromPin(3,500)){again.Start();flags|=128;}return flags;
    }
    public static int Validation(){int flags=0;
        try{PwmChannel.CreateFromPin(-1);}catch(ArgumentOutOfRangeException e){if(e.ParamName=="pin")flags|=1;}
        try{new PwmChannel(Chip(),0,0);}catch(ArgumentOutOfRangeException e){if(e.ParamName=="frequency")flags|=2;}
        try{PwmChannel.CreateFromPin(2,1000,double.NaN);}catch(ArgumentOutOfRangeException){flags|=4;}
        try{PwmChannel.CreateFromPin(2,1000,double.PositiveInfinity);}catch(ArgumentOutOfRangeException){flags|=8;}
        using var pwm=PwmChannel.CreateFromPin(2,1000,0.5);
        try{pwm.DutyCycle=-0.1;}catch(ArgumentOutOfRangeException e){if(e.ParamName=="value"&&pwm.DutyCycle==0.5)flags|=16;}
        try{pwm.DutyCycle=1.1;}catch(ArgumentOutOfRangeException){flags|=32;}
        try{pwm.Frequency=-1;}catch(ArgumentOutOfRangeException){if(pwm.Frequency>=999)flags|=64;}
        try{PwmChannel.CreateFromPin(31);}catch(InvalidOperationException){flags|=128;}return flags;
    }
    public static int Combined(){int flags=0;var adc=new AdcController();using var channel=adc.OpenChannel(0);using var pwm=PwmChannel.CreateFromPin(2,1000,0.0);
        pwm.Start();Sample(0);pwm.DutyCycle=channel.ReadRatio();if(pwm.DutyCycle==0)flags|=1;
        Sample(4095);pwm.DutyCycle=channel.ReadRatio();if(pwm.DutyCycle==1)flags|=2;
        for(int i=0;i<20;i++){Sample(i*200);pwm.DutyCycle=channel.ReadRatio();Collect();}flags|=4;
        using var other=adc.OpenChannel(1);if(other.Controller==adc)flags|=8;
        pwm.Stop();pwm.Start();if(pwm.Frequency>=999)flags|=16;
        if(pwm.DutyCycle>0.92&&pwm.DutyCycle<0.94)flags|=32;
        using var gpio=new GpioController();try{gpio.OpenPin(Pin(0));}catch(InvalidOperationException){flags|=64;}
        try{gpio.OpenPin(2);}catch(InvalidOperationException){flags|=128;}return flags;
    }
}
