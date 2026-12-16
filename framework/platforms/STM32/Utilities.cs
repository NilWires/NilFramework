using System;
using System.Runtime.InteropServices;

namespace nanoFramework.Hardware.Stm32;

public static class Utilities
{
    private static byte[] uniqueId;
    private static uint deviceId,
        revision;
    private static bool idsRead;
    public static byte[] UniqueDeviceId
    {
        get
        {
            if (uniqueId == null)
            {
                var value = new byte[12];
                if (Unique(value, value.Length) < 0)
                    throw new InvalidOperationException("STM32 unique ID read failed.");
                uniqueId = value;
            }
            return uniqueId;
        }
    }

    private static void ReadIds()
    {
        if (idsRead)
            return;
        deviceId = Id();
        revision = Revision();
        idsRead = true;
    }

    public static uint DeviceId
    {
        get
        {
            ReadIds();
            return deviceId;
        }
    }
    public static uint DeviceRevisionId
    {
        get
        {
            ReadIds();
            return revision;
        }
    }

    [DllImport("nilframework", EntryPoint = "hex_stm32_unique_id", CallingConvention = CallingConvention.Cdecl)]
    static extern int Unique(byte[] bytes, int length);

    [DllImport("nilframework", EntryPoint = "hex_stm32_device_id", CallingConvention = CallingConvention.Cdecl)]
    static extern uint Id();

    [DllImport("nilframework", EntryPoint = "hex_stm32_revision_id", CallingConvention = CallingConvention.Cdecl)]
    static extern uint Revision();
}
