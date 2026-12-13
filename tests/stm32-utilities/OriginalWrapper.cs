using System;using NilFramework.Diagnostics;using nanoFramework.Hardware.Stm32;
namespace Stm32UtilityTests;
public static class OriginalWrapper {
 public static int Identity(){DebugLog.Clear();bool boundary=false;try{global::Stm32.ReadDeviceIDs.Program.Main();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}if(!boundary)return 1;
#if DEBUG
  var chars=new char[512];int n=DebugLog.Read(chars,0,chars.Length);string text=new string(chars,0,n);if(!text.Contains("4433221188776655CCBBAA99") || !text.Contains("0413") || !text.Contains("1000"))return 2;
#endif
  return Utilities.UniqueDeviceId.Length==12?255:3;
 }
 public static int Backup(){DebugLog.Clear();bool boundary=false;try{global::Stm32BackupMemory.TestApp.Program.Main();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}if(!boundary)return 1;
  var bytes=new byte[8];BackupMemory.ReadBytes(5,bytes);if(bytes[0]!=0xFA || bytes[1]!=0xCE || bytes[2]!=0xBE || bytes[3]!=0xEF || bytes[7]!=0xEF || BackupMemory.ReadInt64(15)!=9876543210)return 2;
#if DEBUG
  var chars=new char[512];int n=DebugLog.Read(chars,0,chars.Length);string text=new string(chars,0,n);if(!text.Contains("80 bytes") || !text.Contains("Array read from backup memory is different") || !text.Contains("Int64 comparison check!"))return 3;
#endif
  GC.Collect();return 255;
 }
}
