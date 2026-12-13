using System;using System.Runtime.InteropServices;
namespace Windows.Storage.Devices;
public static class SDCard {
 private static int token;
 private static int Check(int status){if(status==-6)throw new NotSupportedException("No SD-card BSP is installed for this route.");if(status<0)throw new System.IO.IOException("SD-card operation failed.");return status;}
 public static bool IsMounted=>token!=0 && Check(State(token))==1;
 public static void MountMMC(bool Data1bit)=>Mount(1,Data1bit?1:4,0,0);
 public static void MountSpi(string SpiController,int ChipSelect){int bus=NilFramework.Compatibility.LegacyBusId.Parse(SpiController,"SPI");if((uint)ChipSelect>255)throw new ArgumentOutOfRangeException(nameof(ChipSelect));Mount(2,0,bus,ChipSelect);}
 private static void Mount(int kind,int width,int bus,int pin){if(token!=0){if(Check(State(token))!=0)throw new InvalidOperationException("SD card is already mounted.");Check(Close(token));token=0;}token=Check(Open(0,kind,width,bus,pin));if(token==0)throw new InvalidOperationException("Invalid SD-card handle.");int result=MountNative(token);if(result<0){int cleanup=Close(token);if(cleanup>=0)token=0;Check(result);}}
 public static void Unmount(){if(token==0)throw new InvalidOperationException("SD card is not mounted.");if(Check(State(token))==1)Check(UnmountNative(token));Check(Close(token));token=0;}
 [DllImport("nilframework",EntryPoint="hex_sdcard_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open(int slot,int kind,int width,int bus,int pin);
 [DllImport("nilframework",EntryPoint="hex_sdcard_mount",CallingConvention=CallingConvention.Cdecl)]static extern int MountNative(int token);
 [DllImport("nilframework",EntryPoint="hex_sdcard_unmount",CallingConvention=CallingConvention.Cdecl)]static extern int UnmountNative(int token);
 [DllImport("nilframework",EntryPoint="hex_sdcard_state",CallingConvention=CallingConvention.Cdecl)]static extern int State(int token);
 [DllImport("nilframework",EntryPoint="hex_sdcard_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int token);
}
