using System.Device.Spi;
using Iot.Device.Adc;
namespace NilFramework.Compatibility.Probes;
public static class Mcp
{
    public static int Read(int channel)
    {
        using var bus=SpiDevice.Create(new SpiConnectionSettings(0,17));
        using var adc=new Mcp3008(bus);
        return adc.Read(channel);
    }
}
