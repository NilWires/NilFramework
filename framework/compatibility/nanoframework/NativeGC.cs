using System;
namespace nanoFramework.Runtime.Native;
public static class GC
{
    public static uint Run(bool compactHeap)
    {
        if(compactHeap)throw new NotSupportedException("This profile uses a non-moving collector.");
        global::System.GC.Collect();
        return global::System.GcRuntime.FreeBytes();
    }
}
