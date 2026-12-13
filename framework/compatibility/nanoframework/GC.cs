using System;
namespace System;
public static class GC {
    public static void Collect(){if(GcRuntime.Collect()!=0)throw new InvalidOperationException("Managed collection failed.");}
    // This profile has no finalization queue. Explicit Dispose owns resources.
    public static void SuppressFinalize(object obj){if(obj==null)throw new ArgumentNullException("obj");}
}
// Exact AOT intrinsic; desktop execution must not silently pretend to collect
// the independent MCU heap. No generation or finalization semantics are added.
internal static class GcRuntime {
    internal static int Collect()=>throw new NotSupportedException("NilFramework AOT collection intrinsic");
    internal static uint FreeBytes()=>throw new NotSupportedException("NilFramework AOT heap statistics intrinsic");
}
