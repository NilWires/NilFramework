using System;
namespace LegacyDeviceTests;
public static class Drivers {
 private static nanoFramework.Drivers.L3GD20 gyro;
 private static nanoframework.Drivers.GPS.IesShieldGps gps;
 public static int Gyro(){
  if(gyro==null){gyro=new nanoFramework.Drivers.L3GD20("SPI5",7);gyro.Initialize();}
  if(gyro.ChipID!=0xD4 || gyro.ChipID!=0xD4)return 1;
  GC.Collect();var xyz=gyro.GetXYZ();
  // Preserve the upstream driver's unsigned assembly of the signed sensor data.
  if(xyz.Length!=3 || xyz[0]!=1000 || xyz[1]!=63536 || xyz[2]!=3000)return 2;
  return 255;
 }
 public static int Gps(){
  if(gps==null)gps=new nanoframework.Drivers.GPS.IesShieldGps("I2C1");
  GC.Collect();var date=gps.GetDateTime();
  if(gps.Address!=0x68 || date.Year!=2026 || date.Month!=11 || date.Day!=19 || date.Hour!=12 || date.Minute!=34 || date.Second!=56)return 1;
  if(gps.GetPitch()!=-12 || gps.GetRoll()!=23 || gps.GetHeading()!=123.5f || gps.GetSpeed()!=45.6f)return 2;
  float latitude=gps.GetLatitude(),longitude=gps.GetLongitude();
  if(latitude<52.4999f || latitude>52.5001f || longitude> -21.2499f || longitude< -21.2501f)return 3;
  return 255;
 }
}
