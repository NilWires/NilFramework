using System;
using System.Device.I2c;
using System.Device.Spi;
using Iot.Device.At24cxx;
using Iot.Device.Relay;
using Iot.Device.Adc;

namespace NilFramework.Compatibility.Models;
public static class Cases
{
    public static int At24Bulk(int a, int b)
    {
        using var bus = I2cDevice.Create(new I2cConnectionSettings(0, 0x50));
        using var chip = new At24c32(bus);
        int address = 0x120 + (a & 7);
        byte[] data = { (byte)a, (byte)b, 42 };
        int written = (int)chip.Write(address, data);
        byte[] read = chip.Read(address, 3);
        return written * 1000 + read[0] + read[1] + read[2];
    }
    public static int At24Rollover(int a, int b)
    {
        using var bus = I2cDevice.Create(new I2cConnectionSettings(0, 0x50));
        using var chip = new At24c32(bus);
        int written = (int)chip.WriteByte(chip.Size - 1, (byte)a);
        return written * 1000 + chip.ReadByte(chip.Size - 1) + chip.ReadByte();
    }
    public static int At24Bounds(int a, int b)
    {
        using var bus = I2cDevice.Create(new I2cConnectionSettings(0, 0x50));
        using var chip = new At24c32(bus);
        int result = 0;
        try { chip.Write(-1, new byte[1]); } catch (ArgumentOutOfRangeException) { result += 1; }
        try { chip.Write(0, new byte[33]); } catch (ArgumentOutOfRangeException) { result += 10; }
        // Record upstream's last-address bulk-read restriction, without patching it.
        try { chip.Read(chip.Size - 1, 1); } catch (ArgumentOutOfRangeException) { result += 100; }
        return result;
    }
    public static int At24Short(int a, int b)
    {
        using var bus = I2cDevice.Create(new I2cConnectionSettings(0, 0x50));
        using var chip = new At24c32(bus);
        return (int)chip.WriteByte(0x123, (byte)a);
    }
    public static int RelayNull(int a, int b)
    {
        try { _ = new Unit4Relay(null!); }
        catch (ArgumentNullException) { return 7; }
        return -1;
    }
    public static int RelaySet(int a, int b)
    {
        using var bus = I2cDevice.Create(new I2cConnectionSettings(0, 0x26));
        var chip = new Unit4Relay(bus);
        chip.SetAllLedAndRelay((a & 1) == 0 ? State.Off : State.On);
        return a;
    }
    public static int RelayModify(int a, int b)
    {
        using var bus = I2cDevice.Create(new I2cConnectionSettings(0, 0x26));
        var chip = new Unit4Relay(bus);
        chip.SetRelay((byte)(a & 3), (b & 1) == 0 ? State.Off : State.On);
        chip.SynchronizedMode = true;
        return chip.SynchronizedMode ? 1 : 0;
    }
    public static int ModuleSet(int a, int b)
    {
        using var bus = I2cDevice.Create(new I2cConnectionSettings(0, 0x26));
        var chip = new Module4Relay(bus);
        chip.SetAllRelays((a & 1) == 0 ? State.Off : State.On);
        return a;
    }
    private static SpiDevice Spi() => SpiDevice.Create(new SpiConnectionSettings(0, 17));
    public static int McpRead(int a, int b)
    {
        using var bus = Spi(); using var chip = new Mcp3008(bus);
        return chip.Read(a & 7);
    }
    public static int McpInvalid(int a, int b)
    {
        using var bus = Spi(); using var chip = new Mcp3008(bus);
        try { return chip.Read(a); }
        catch (ArgumentOutOfRangeException e) { return e.ParamName == "ADC channel must be within the range 0-7." ? 8 : -8; }
    }
    public static int McpBadData(int a, int b)
    {
        using var bus = Spi(); using var chip = new Mcp3008(bus);
        try { return chip.Read(a & 7); }
        catch (InvalidOperationException e) { return e.Message == "Invalid data was read from the sensor" ? 12 : -12; }
    }
    public static int McpNull(int a, int b)
    {
        try { _ = new Mcp3008(null!); }
        catch (ArgumentNullException e) { return e.ParamName == "spiDevice" ? 7 : -7; }
        return -1;
    }
    public static int Copies(int a, int b)
    {
        byte[] data = { 1, 2, 3, 4, 5 };
        Array.Copy(data, 0, data, 1, 4);
        Array.Copy(data, 1, data, 0, 4);
        byte[] copy = new byte[5]; data.CopyTo(copy, 0);
        Array.Copy(copy, data, 5);
        Array.Copy(data, 5, data, 5, 0);
        return data[0] + data[1] * 10 + data[2] * 100 + data[3] * 1000 + data[4] * 10000;
    }
    public static int CopyErrors(int a, int b)
    {
        byte[] data = { 1, 2, 3 }; int result = 0;
        try { Array.Copy((byte[])null!, data, 0); } catch (ArgumentNullException) { result += 1; }
        try { Array.Copy(data, -1, data, 0, 1); } catch (ArgumentOutOfRangeException) { result += 10; }
        try { Array.Copy(data, 0, data, 0, -1); } catch (ArgumentOutOfRangeException) { result += 100; }
        try { Array.Copy(data, 0, data, int.MaxValue, 1); } catch (ArgumentException) { result += 1000; }
        try { data.CopyTo(new byte[1], 0); } catch (ArgumentException) { result += 10000; }
        try { ((byte[])null!).CopyTo(data, 0); } catch (NullReferenceException) { result += 100000; }
        return result + data[0] * 1000000;
    }
    public static int WideMask(int a, int b) => (int)(((1L << a) - 1) ^ ((long)b >> a));
    public static int Divide(int a, int b)
    {
        try { return a / b; }
        catch (DivideByZeroException) { return 11; }
        catch (OverflowException) { return 9; }
    }
    public static int Remainder(int a, int b)
    {
        try { return a % b; }
        catch (DivideByZeroException) { return 11; }
        catch (OverflowException) { return 9; }
    }
    public static int UnsignedDivide(int a, int b)
    {
        try { return (int)((uint)a / (uint)b); }
        catch (DivideByZeroException) { return 11; }
    }
    public static int UnsignedRemainder(int a, int b)
    {
        try { return (int)((uint)a % (uint)b); }
        catch (DivideByZeroException) { return 11; }
    }
    public static int Text(int a, int b)
    {
        string text = $"value={a}";
        return text.Length * 1000 + text[6] + text[text.Length - 1];
    }
    public static int Switch(int a, int b)
    {
        switch (a) { case 0: return b + 10; case 1: return b + 20; case 2: return b + 30; case 3: return b + 40; case 4: return b + 50; default: return b - 1; }
    }
}
