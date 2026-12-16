using System;
using System.Runtime.InteropServices;

namespace nanoFramework.Hardware.Esp32;

// The members and values of EspNativeError and Sleep.WakeupCause are those of nanoFramework.Hardware.Esp32
// (Copyright (c) .NET Foundation and Contributors, MIT; see THIRD-PARTY-NOTICES.txt). The code is NilFramework's.
public enum EspNativeError : int
{
    OK = 0,
    FAIL = -1,
    NO_MEM = 0x101,
    INVALID_ARG = 0x102,
    INVALID_STATE = 0x103,
    INVALID_SIZE = 0x104,
    NOT_FOUND = 0x105,
    NOT_SUPPORTED = 0x106,
    TIMEOUT = 0x107,
    INVALID_RESPONSE = 0x108,
    INVALID_CRC = 0x109,
    INVALID_VERSION = 0x10A,
    INVALID_MAC = 0x10B,
    WIFI_BASE = 0x3000,
}

// Selected timer sleep profile. GPIO/touch/ULP/UART wakeup configuration is not
// inferred; applications must manage active peripherals before entering sleep.
public class Sleep
{
    public enum WakeupCause
    {
        Undefined = 0,
        Ext0 = 2,
        Ext1 = 3,
        Timer = 4,
        TouchPad = 5,
        Ulp = 6,
        Gpio = 7,
        Uart = 8,
        Wifi = 9,
        CoCpu = 10,
        CoCpuTrapTrig = 11,
        Bt = 12,
    }

    public static EspNativeError EnableWakeupByTimer(TimeSpan time)
    {
        if (time.Ticks < 0)
            return EspNativeError.INVALID_ARG;
        return (EspNativeError)Timer((ulong)time.Ticks / 10);
    }

    public static WakeupCause GetWakeupCause()
    {
        int value = Cause();
        if (value < 0)
            throw new InvalidOperationException("Failed to query ESP32 wakeup cause.");
        return (WakeupCause)value;
    }

    public static EspNativeError StartLightSleep() => (EspNativeError)Light();

    public static void StartDeepSleep()
    {
        Deep();
        throw new InvalidOperationException("Deep sleep returned unexpectedly.");
    }

    [DllImport("nilframework", EntryPoint = "hex_esp32_sleep_timer", CallingConvention = CallingConvention.Cdecl)]
    static extern int Timer(ulong microseconds);

    [DllImport("nilframework", EntryPoint = "hex_esp32_sleep_cause", CallingConvention = CallingConvention.Cdecl)]
    static extern int Cause();

    [DllImport("nilframework", EntryPoint = "hex_esp32_sleep_light", CallingConvention = CallingConvention.Cdecl)]
    static extern int Light();

    [DllImport("nilframework", EntryPoint = "hex_esp32_sleep_deep", CallingConvention = CallingConvention.Cdecl)]
    static extern void Deep();
}
