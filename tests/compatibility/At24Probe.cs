using System.Device.I2c;
using Iot.Device.At24cxx;
namespace NilFramework.Compatibility.Probes;
public static class At24
{
    public static int ReadWrite(int value)
    {
        using var bus=I2cDevice.Create(new I2cConnectionSettings(0,0x50));
        using var eeprom=new At24c32(bus);
        // Scope is intentionally named: not the whole library API, no Array.CopyTo.
        uint count=eeprom.WriteByte(0x123,(byte)value);
        return (int)count+eeprom.ReadByte(0x123);
    }
}
