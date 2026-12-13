using System;using NilFramework.Diagnostics;
public static class InteropSampleWrapper {
 public static int Run(){DebugLog.Clear();bool boundary=false;try{Test.Interop.Program.Main();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}
 if(!boundary)return 1;
 var serial=NF.AwesomeLib.Utilities.HardwareSerial;if(serial.Length!=12)return 2;for(int i=0;i<12;i++)if(serial[i]!=0xA0+i)return 3;
 if(new NF.AwesomeLib.Math().SuperComplicatedCalculation(-2.5)!=48.25)return 4;
#if DEBUG
 var chars=new char[512];int n=DebugLog.Read(chars,0,chars.Length);var text=new string(chars,0,n);if(!text.Contains("cpu serial number: A0A1A2A3A4A5A6A7A8A9AAAB") || !text.Contains("calculation result: "))return 5;
#endif
 return 255;
 }
}
