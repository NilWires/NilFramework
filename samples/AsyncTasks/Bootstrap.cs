using System;
using System.Runtime.InteropServices;
namespace NilFramework.Samples.AsyncTasks;
// SDK compile/link entry. Pin routing is explicit in native/pico.c.
public static class Bootstrap {
    [DllImport("nilframework",EntryPoint="hex_async_sample_init",CallingConvention=CallingConvention.Cdecl)]private static extern int Init();
    [DllImport("nilframework",EntryPoint="hex_async_sample_deinit",CallingConvention=CallingConvention.Cdecl)]private static extern int Deinit();
    public static int Main() {
        if(Init()!=0)throw new InvalidOperationException("Sample bus configuration failed.");
        try{return Program.Main();}
        finally{if(Deinit()!=0)throw new InvalidOperationException("Sample bus cleanup failed.");}
    }
}
