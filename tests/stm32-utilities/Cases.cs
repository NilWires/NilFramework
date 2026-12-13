using System;using nanoFramework.Hardware.Stm32;
namespace Stm32UtilityTests;
public static class Cases {
 public static int Identity(){var id=Utilities.UniqueDeviceId;if(id.Length!=12 || id[0]!=0x44 || id[3]!=0x11 || id[4]!=0x88 || id[11]!=0x99 || Utilities.DeviceId!=0x413 || Utilities.DeviceRevisionId!=0x1000)return 1;GC.Collect();if(!ReferenceEquals(id,Utilities.UniqueDeviceId))return 2;byte saved=id[2];id[2]=7;if(Utilities.UniqueDeviceId[2]!=7)return 3;id[2]=saved;return 255;}
 public static int Values(){if(BackupMemory.Size!=80)return 1;var initial=new byte[80];for(int i=0;i<initial.Length;i++)initial[i]=0xA5;BackupMemory.WriteBytes(0,initial);
  BackupMemory.WriteInt64(5,long.MinValue+7);if(BackupMemory.ReadInt64(5)!=long.MinValue+7 || BackupMemory.ReadByte(4)!=0xA5 || BackupMemory.ReadByte(13)!=0xA5)return 2;
  BackupMemory.WriteUInt64(15,ulong.MaxValue);if(BackupMemory.ReadUInt64(15)!=ulong.MaxValue || BackupMemory.ReadByte(14)!=0xA5 || BackupMemory.ReadByte(23)!=0xA5)return 3;
  BackupMemory.WriteInt16(25,short.MinValue);BackupMemory.WriteUInt16(27,ushort.MaxValue);BackupMemory.WriteInt32(29,int.MinValue);BackupMemory.WriteUInt32(33,uint.MaxValue);
  if(BackupMemory.ReadInt16(25)!=short.MinValue || BackupMemory.ReadUInt16(27)!=ushort.MaxValue || BackupMemory.ReadInt32(29)!=int.MinValue || BackupMemory.ReadUInt32(33)!=uint.MaxValue)return 4;
  BackupMemory.WriteSingle(37,BitConverter.Int32BitsToSingle(unchecked((int)0xFFC12345)));if(BitConverter.SingleToInt32Bits(BackupMemory.ReadSingle(37))!=unchecked((int)0xFFC12345))return 5;
  BackupMemory.WriteBoolean(41,true);BackupMemory.WriteBoolean(42,false);if(!BackupMemory.ReadBoolean(41) || BackupMemory.ReadBoolean(42))return 6;
  var date=new DateTime(2026,11,19,7,8,9);BackupMemory.WriteDateTime(43,date);BackupMemory.WriteTimeSpan(51,new TimeSpan(-1234567890123));if(BackupMemory.ReadDateTime(43).Ticks!=date.Ticks || BackupMemory.ReadTimeSpan(51).Ticks!=-1234567890123)return 7;
  BackupMemory.WriteString(59,"A\u00E9\u1234\0");if(BackupMemory.ReadString(59,4)!="A\u00E94\0")return 8;
  var last=new byte[]{1,2,3};BackupMemory.WriteBytes(77,last);var copy=new byte[3];BackupMemory.ReadBytes(77,copy);if(copy[0]!=1 || copy[2]!=3 || BackupMemory.ReadByte(76)!=0xA5)return 9;BackupMemory.WriteBytes(80,new byte[0]);BackupMemory.ReadBytes(80,new byte[0]);GC.Collect();return 255;
 }
 public static int Bounds(){BackupMemory.WriteByte(79,0x71);
  try{BackupMemory.WriteInt16(79,1);return 1;}catch(ArgumentOutOfRangeException){}if(BackupMemory.ReadByte(79)!=0x71)return 2;
  try{BackupMemory.ReadBytes(uint.MaxValue,new byte[1]);return 3;}catch(ArgumentOutOfRangeException){}
  try{BackupMemory.WriteBytes(0,null);return 4;}catch(ArgumentNullException){}try{BackupMemory.ReadBytes(0,null);return 5;}catch(ArgumentNullException){}
  try{BackupMemory.ReadString(0,uint.MaxValue);return 6;}catch(ArgumentOutOfRangeException){}try{BackupMemory.WriteString(0,null);return 7;}catch(ArgumentNullException){}
  try{BackupMemory.WriteBytes(81,new byte[0]);return 8;}catch(ArgumentOutOfRangeException){}return 255;
 }
 public static int Unavailable(){try{int size=BackupMemory.Size;return size+1;}catch(NotSupportedException){return 255;}}
}
