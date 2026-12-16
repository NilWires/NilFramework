using System;

namespace NilFramework.Scheduling;

public static partial class Scheduler
{
    internal sealed class NativeRegistration
    {
        internal readonly NativePump Pump;
        internal readonly int Slot;
        internal bool Active;

        internal NativeRegistration(NativePump pump, int slot)
        {
            Pump = pump;
            Slot = slot;
        }
    }

    private static NativeRegistration[] nativeSources;
    private static int nativeCursor;

    // Reserve all managed storage before the caller acquires its native resource.
    internal static NativeRegistration ReserveNative(NativePump pump)
    {
        if (pump == null)
            throw new ArgumentNullException(nameof(pump));
        if (nativeSources == null)
            nativeSources = new NativeRegistration[4];
        for (int i = 0; i < nativeSources.Length; i++)
            if (nativeSources[i] == null)
            {
                var registration = new NativeRegistration(pump, i);
                nativeSources[i] = registration;
                return registration;
            }
        throw new InvalidOperationException("Native scheduler source capacity exceeded (4).");
    }

    private static bool OwnsNative(NativeRegistration item) =>
        item != null
        && nativeSources != null
        && item.Slot >= 0
        && item.Slot < nativeSources.Length
        && ReferenceEquals(nativeSources[item.Slot], item);

    internal static void ActivateNative(NativeRegistration item)
    {
        if (!OwnsNative(item) || item.Active)
            throw new InvalidOperationException("Invalid native source reservation.");
        item.Active = true;
    }

    internal static void ReleaseNative(NativeRegistration item)
    {
        if (!OwnsNative(item))
            throw new InvalidOperationException("Invalid native source reservation.");
        item.Active = false;
        nativeSources[item.Slot] = null;
    }

    private static bool PollNativeSource()
    {
        int span = nativeSources == null ? 1 : nativeSources.Length + 1;
        for (int visited = 0; visited < span; visited++)
        {
            int slot = nativeCursor;
            nativeCursor = (nativeCursor + 1) % span;
            if (slot == 0)
            {
                var legacy = NativeEventService;
                if (legacy != null && legacy())
                    return true;
            }
            else
            {
                var item = nativeSources[slot - 1];
                if (item != null && item.Active && item.Pump())
                    return true;
            }
        }
        return false;
    }
}
