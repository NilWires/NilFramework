using System.Device.Gpio;
namespace NilFramework.Samples.AsyncTasks;
// The BSP owns SDK routing/startup; this application uses ordinary device APIs.
// I2C's known bytes in Program.cs are an SDK-model fixture, not a sensor protocol.
public static class BoardBootstrap
{
    public static int Main()
    {
        using(var controller=new GpioController())
        using(var pin=controller.OpenPin(5,PinMode.Output))
        {
            pin.Write(PinValue.High);if((int)pin.Read()!=1)return 4;
            pin.Write(PinValue.Low);if((int)pin.Read()!=0)return 5;
        }
        return Program.Main();
    }
}
