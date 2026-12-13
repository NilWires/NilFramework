using System;
namespace System.Device;

// Minimum-duration wait for the single-context polling profile. Yield is allowed,
// not guaranteed; this is not a substitute for Thread.Sleep or a scheduler.
public static partial class DelayHelper
{
    public static void DelayMicroseconds(int microseconds,bool allowThreadYield)
    {
        if(microseconds<0) throw new ArgumentOutOfRangeException(nameof(microseconds));
        if(Delay(microseconds,allowThreadYield ? 1 : 0)<0) throw new InvalidOperationException("Delay adapter failed.");
    }

}
