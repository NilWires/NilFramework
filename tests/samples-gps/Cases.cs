using System;
using System.Runtime.InteropServices;
using nanoframework.Drivers.GPS;
public static class GpsCases {
 [DllImport("nilframework",EntryPoint="model_gps_mode",CallingConvention=CallingConvention.Cdecl)]static extern void Mode(int value);
 public static int Run(){
  var gps=new IesShieldGps(1);Mode(0);
  if(gps.Address!=0x68 || gps.GetDateTime().ToString("u")!="2024-02-29 12:34:56Z")return 1;
  if(gps.GetLatitude()!=52.5f || gps.GetLongitude()!=-21.25f || gps.GetHeading()!=123.5f || gps.GetSpeed()!=5.5f || gps.GetPitch()!=-5 || gps.GetRoll()!=7)return 2;
  Mode(1);if(gps.GetDateTime().Ticks!=0)return 3;
  Mode(2);try{gps.GetDateTime();return 4;}catch(ArgumentOutOfRangeException){}
  Mode(4);try{gps.GetDateTime();return 7;}catch(ArgumentOutOfRangeException){}
  Mode(5);if(gps.GetLatitude()!=-52.5f || gps.GetLongitude()!=21.25f)return 8;
  Mode(3);if(gps.GetPitch()!=0)return 5; // Upstream ignores the returned NACK transfer status.
  Mode(0);return gps.GetSpeed()==5.5f?255:6;
 }
}
