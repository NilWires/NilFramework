using System;
using System.Device.I2c;
using Iot.Device.Bh1750fvi;
using Iot.Device.Ads1115;
using UnitsNet;
namespace NilFramework.Compatibility.Models;

public static class SensorCases
{
    private static int Hash(double value) { long bits=BitConverter.DoubleToInt64Bits(value); return (int)bits^(int)(bits>>32); }
    private static I2cDevice BhBus() => I2cDevice.Create(new I2cConnectionSettings(0,0x23));
    private static I2cDevice AdsBus() => I2cDevice.Create(new I2cConnectionSettings(0,0x48));
    private static MeasuringRange Range(int b) => (MeasuringRange)((b&7)>5 ? 5 : b&7);
    private static double Transmittance(int a) => (a&3) switch {0=>0.272,1=>1.0,2=>2.225,_=>0.5};
    private static MeasuringMode Mode(int b) => (MeasuringMode)((b&7) switch {0=>0x10,1=>0x11,2=>0x13,3=>0x20,4=>0x21,_=>0x23});
    public static int BhRead(int a,int b)
    {
        using var bus=BhBus(); using var chip=new Bh1750fvi(bus,Mode(b),Transmittance(a));
        return Hash(chip.Illuminance.Lux);
    }
    public static int BhUnits(int a,int b)
    {
        using var bus=BhBus(); using var chip=new Bh1750fvi(bus,Mode(b),Transmittance(a));
        return Hash(Illuminance.FromKilolux(chip.Illuminance.Kilolux).Lux);
    }
    public static int BhBounds(int a,int b)
    {
        using var bus=BhBus();
        try { using var chip=new Bh1750fvi(bus,lightTransmittance:0.1); }
        catch(ArgumentOutOfRangeException e) { return e.ParamName=="transmittance" ? 8 : -8; }
        return -1;
    }
    public static int BhNull(int a,int b)
    {
        try { _=new Bh1750fvi(null!); } catch(ArgumentNullException e) { return e.ParamName=="i2cDevice" ? 7 : -7; }
        return -1;
    }
    private static Ads1115 Ads(int a,int b) => new Ads1115(AdsBus(),(InputMultiplexer)((a>>16)&7),Range(b),(DataRate)((b>>3)&7),(a&1)==0 ? DeviceMode.Continuous : DeviceMode.PowerDown);
    public static int AdsRaw(int a,int b) { using var chip=Ads(a,b); return chip.ReadRaw(); }
    public static int AdsVoltage(int a,int b) { using var chip=Ads(a,b); return Hash(chip.ReadVoltage().Volts); }
    public static int AdsRoundtrip(int a,int b)
    {
        using var chip=Ads(a,b);
        short raw=(short)a; return chip.VoltageToRaw(chip.RawToVoltage(raw));
    }
    public static int AdsUnits(int a,int b)
    {
        using var chip=Ads(a,b); ElectricPotential value=chip.ReadVoltage();
        return Hash(ElectricPotential.FromMillivolts(value.Millivolts).Volts);
    }
    public static int AdsHalfRound(int a,int b)
    {
        using var chip=Ads(a,b);
        double step=chip.MaxVoltageFromMeasuringRange(Range(b)).Volts/32768;
        return chip.VoltageToRaw(ElectricPotential.FromVolts(((a%100)+0.5)*step));
    }
    public static int AdsBusy(int a,int b) { using var chip=Ads(a,b); return chip.ReadRaw(); }
    public static int AdsTimeout(int a,int b)
    {
        // The driver constructor owns no bus cleanup when it fails: keep caller lease.
        using var bus=AdsBus();
        try { using var chip=new Ads1115(bus); }
        catch(TimeoutException e) { return e.Message=="Timeout waiting for ADC to complete conversion" ? 19 : -19; }
        return -1;
    }
    public static int AdsNull(int a,int b)
    {
        try { _=new Ads1115(null!); } catch(ArgumentNullException e) { return e.ParamName=="i2cDevice" ? 7 : -7; }
        return -1;
    }
}
