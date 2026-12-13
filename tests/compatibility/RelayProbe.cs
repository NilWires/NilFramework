using System.Device.I2c;
using Iot.Device.Relay;
namespace NilFramework.Compatibility.Probes;
public static class Relay
{
    public static int Set(int value)
    {
        using var bus = I2cDevice.Create(new I2cConnectionSettings(0, 0x26));
        var relay = new Unit4Relay(bus);
        relay.SetAllLedAndRelay(value == 0 ? State.Off : State.On);
        return value;
    }
}
