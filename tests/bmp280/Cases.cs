using System;
using System.Device.I2c;
using System.IO;
using System.Runtime.InteropServices;
using Iot.Device.Bmxx80;
using Iot.Device.Common;
using UnitsNet;

namespace Bmp280Tests;
public static class Cases
{
    static void Check(bool condition) { if (!condition) throw new InvalidOperationException("BMP280 model assertion"); }
    static bool Near(double actual,double expected,double tolerance) => Math.Abs(actual-expected)<tolerance;
    [DllImport("nilframework",EntryPoint="bmp_model_reset",CallingConvention=CallingConvention.Cdecl)] static extern void Reset();
    [DllImport("nilframework",EntryPoint="bmp_model_identity",CallingConvention=CallingConvention.Cdecl)] static extern void Identity(int id);

    public static int Compensation()
    {
        Reset();
        using var sensor=new Bmp280(I2cDevice.Create(new I2cConnectionSettings(0,0x76)));
        Check(sensor.TryReadTemperature(out var temperature));
        Check(Near(temperature.DegreesCelsius,25.08,0.01));
        Check(sensor.TryReadPressure(out var pressure));
        Check(Near(pressure.Pascals,100653.27,0.02));
        var result=sensor.Read();
        Check(result.TemperatureIsValid && result.PressureIsValid);
        Check(Near(result.Temperature.DegreesCelsius,25.08,0.01) && Near(result.Pressure.Pascals,100653.27,0.02));
        return 255;
    }
    public static int Skipped()
    {
        Reset();
        using var sensor=new Bmp280(I2cDevice.Create(new I2cConnectionSettings(0,0x76)));
        sensor.TemperatureSampling=Sampling.Skipped;
        sensor.PressureSampling=Sampling.Skipped;
        Check(!sensor.TryReadTemperature(out _));Check(!sensor.TryReadPressure(out _));
        return 255;
    }
    public static int InvalidIdentity()
    {
        Reset();Identity(0);
        using (var device=I2cDevice.Create(new I2cConnectionSettings(0,0x76)))
        {
            bool rejected=false;
            try { using var sensor=new Bmp280(device); } catch(IOException) { rejected=true; }
            Check(rejected);
        }
        Reset();
        using var next=new Bmp280(I2cDevice.Create(new I2cConnectionSettings(0,0x76)));
        Check(next.TryReadTemperature(out var value) && Near(value.DegreesCelsius,25.08,0.01));
        return 255;
    }
    public static int Weather()
    {
        var sea=Pressure.FromPascals(101325);var temperature=Temperature.FromDegreesCelsius(20);
        Check(Near(WeatherHelper.CalculateAltitude(sea).Meters,0,0.000001));
        var altitude=Length.FromMeters(500);
        var pressure=WeatherHelper.CalculatePressure(sea,altitude,temperature);
        Check(Near(WeatherHelper.CalculateSeaLevelPressure(pressure,altitude,temperature).Pascals,101325,0.0001));
        var vapor=WeatherHelper.CalculateSaturatedVaporPressureOverWater(temperature).Pascals;
        Check(vapor>2300 && vapor<2400);
        var dew=WeatherHelper.CalculateDewPoint(temperature,RelativeHumidity.FromPercent(50)).DegreesCelsius;
        Check(dew>9 && dew<10);
        var values=new[]{vapor,dew,pressure.Pascals,
            WeatherHelper.CalculateAltitude(Pressure.FromPascals(95000),sea,temperature).Meters,
            WeatherHelper.CalculateHeatIndex(Temperature.FromDegreesCelsius(30),RelativeHumidity.FromPercent(70)).DegreesCelsius,
            WeatherHelper.CalculateSaturatedVaporPressureOverIce(Temperature.FromDegreesCelsius(-10)).Pascals};
        for(int i=0;i<values.Length;i++)
        {
            double expected=WeatherGolden.At(i);
            Check(Near(values[i],expected,Math.Max(1e-9,Math.Abs(expected)*1e-12)));
        }
        return 255;
    }
}
