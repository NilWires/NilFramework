using System;
using System.Collections;
using System.Runtime.InteropServices;
namespace nanoFramework.Device.OneWire;
// Explicit Dispose is required by the compact profile (no finalizer queue).
public class OneWireHost : IDisposable {
 private int handle,lastDiscrepancy;private bool lastDevice;private byte[] serialNumber;
 public OneWireHost(){serialNumber=new byte[8];handle=Check(Open());if(handle==0)throw new InvalidOperationException("Invalid 1-Wire handle.");}
 private static int Check(int value){if(value==-6)throw new NotSupportedException("1-Wire BSP provider is not installed.");if(value<0)throw new InvalidOperationException("1-Wire operation failed: "+value.ToString());return value;}
 private void Alive(){if(handle==0)throw new ObjectDisposedException(nameof(OneWireHost));}
 public byte[] SerialNumber {get{Alive();return serialNumber;}set{Alive();if(value==null)throw new ArgumentNullException(nameof(value));if(value.Length!=8)throw new ArgumentException("A 1-Wire ROM is eight bytes.");serialNumber=value;}}
 public bool TouchReset(){Alive();return Check(Reset(handle))!=0;}
 public bool TouchBit(bool value){Alive();return Check(Bit(handle,value?1:0))!=0;}
 public byte TouchByte(byte value){Alive();return (byte)Check(Byte(handle,value));}
 public byte WriteByte(byte value)=>TouchByte(value)==value?(byte)1:(byte)0;
 public byte ReadByte()=>TouchByte(255);
 private void ResetSearch(){lastDiscrepancy=0;lastDevice=false;}
 public bool FindFirstDevice(bool performResetBeforeSearch,bool searchWithAlarmCommand){Alive();ResetSearch();return FindNextDevice(performResetBeforeSearch,searchWithAlarmCommand);}
 public bool FindNextDevice(bool performResetBeforeSearch,bool searchWithAlarmCommand){
  Alive();if(lastDevice)return false;
  try {
   if(performResetBeforeSearch && !TouchReset()){ResetSearch();return false;}
   if(WriteByte(searchWithAlarmCommand?(byte)0xEC:(byte)0xF0)==0){ResetSearch();return false;}
   int lastZero=0;
   for(int position=1;position<=64;position++){
    bool bit=TouchBit(true),opposite=TouchBit(true);if(bit && opposite){ResetSearch();return false;}
    int index=(position-1)>>3,mask=1<<((position-1)&7);bool direction;
    if(bit!=opposite)direction=bit;
    else {direction=position<lastDiscrepancy?(serialNumber[index]&mask)!=0:position==lastDiscrepancy;if(!direction)lastZero=position;}
    if(direction)serialNumber[index]=(byte)(serialNumber[index]|mask);else serialNumber[index]=(byte)(serialNumber[index]&~mask);
    // A sent zero must also read zero; a released one can be pulled low by
    // devices taking the other branch, so only the slot status is checked.
    TouchBit(direction);
   }
   int crc=0;for(int i=0;i<8;i++){int value=serialNumber[i];for(int b=0;b<8;b++){int mix=(crc^value)&1;crc>>=1;if(mix!=0)crc^=0x8C;value>>=1;}}
   if(crc!=0 || serialNumber[0]==0){ResetSearch();return false;}
   lastDiscrepancy=lastZero;lastDevice=lastZero==0;return true;
  }catch{ResetSearch();throw;}
 }
 public ArrayList FindAllDevices(){Alive();var result=new ArrayList();bool found=FindFirstDevice(true,false);while(found){if(result.Count>=256)throw new NotSupportedException("1-Wire discovery exceeds the compact 256-device limit.");var copy=new byte[8];Array.Copy(serialNumber,copy,8);result.Add(copy);found=FindNextDevice(true,false);}foreach(byte[] rom in result){string text="";for(int i=0;i<8;i++)text+=rom[i].ToString("X2");Console.WriteLine(text);}return result;}
 protected virtual void Dispose(bool disposing){if(handle==0)return;Check(Close(handle));handle=0;ResetSearch();}
 public void Dispose(){Dispose(true);}
 [DllImport("nilframework",EntryPoint="hex_onewire_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open();
 [DllImport("nilframework",EntryPoint="hex_onewire_reset",CallingConvention=CallingConvention.Cdecl)]static extern int Reset(int handle);
 [DllImport("nilframework",EntryPoint="hex_onewire_bit",CallingConvention=CallingConvention.Cdecl)]static extern int Bit(int handle,int value);
 [DllImport("nilframework",EntryPoint="hex_onewire_byte",CallingConvention=CallingConvention.Cdecl)]static extern int Byte(int handle,int value);
 [DllImport("nilframework",EntryPoint="hex_onewire_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int handle);
}
