using System;
using System.Runtime.InteropServices;

namespace nanoFramework.Hardware.Stm32;

public static class RTC
{
    private static void Check(int status)
    {
        if (status == -6)
            throw new NotSupportedException("STM32 RTC alarm provider/capability is not installed.");
        if (status < 0)
            throw new InvalidOperationException("STM32 RTC alarm operation failed.");
    }

    public static void SetAlarm(DateTime time) => Check(Set(time.Day, time.Hour, time.Minute, time.Second));

    public static DateTime GetAlarm()
    {
        Check(Get(out int calendar, out int alarm));
        int year = calendar >> 16,
            month = (calendar >> 8) & 255,
            currentDay = calendar & 255,
            day = (alarm >> 24) & 255;
        try
        {
            var current = new DateTime(year, month, currentDay);
            if (day < current.Day)
            {
                month++;
                if (month == 13)
                {
                    month = 1;
                    year++;
                }
            }
            return new DateTime(year, month, day, (alarm >> 16) & 255, (alarm >> 8) & 255, alarm & 255);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new InvalidOperationException("RTC alarm day is absent from the projected calendar month.");
        }
    }

    [DllImport("nilframework", EntryPoint = "hex_stm32_rtc_alarm_set", CallingConvention = CallingConvention.Cdecl)]
    static extern int Set(int day, int hour, int minute, int second);

    [DllImport("nilframework", EntryPoint = "hex_stm32_rtc_alarm_get", CallingConvention = CallingConvention.Cdecl)]
    static extern int Get(out int calendar, out int alarm);
}
