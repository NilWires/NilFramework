using System.Device.I2c;
using Iot.Device.At24cxx;
namespace NilFramework.Compatibility.Probes;
public static class At24Bulk
{
    public static int Write(int value)
    {
        using var bus = I2cDevice.Create(new I2cConnectionSettings(0, 0x50));
        using var eeprom = new At24c32(bus);
        return (int)eeprom.Write(0x120, new byte[] { (byte)value, 42 });
    }
}
