using System.Device.Adc;
using System.Device.Pwm;
namespace NilFramework.Samples.AnalogControl;

public static class Program {
    // Native board startup supplies allowed ADC/PWM routes before this entry.
    // Channel 0 is an ADC logical channel; 2 is a logical GPIO, not a header pin.
    public static int Run() {
        var adc=new AdcController();
        using var sensor=adc.OpenChannel(0);
        using var output=PwmChannel.CreateFromPin(2,frequency:1000,dutyCyclePercentage:0);
        output.Start();
        for(int i=0;i<10;i++)output.DutyCycle=sensor.ReadRatio();
        output.Stop();
        return 255;
    }
}
