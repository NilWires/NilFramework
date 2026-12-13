using System.Runtime.InteropServices;
using NilFramework.Interop;
namespace NilFramework.Samples.Libraries;
public sealed class Device : BaseDevice,ITransformer {
    private static int seed;
    static Device(){seed=5;}
    public override int Tag()=>9+seed;
    public Reading Transform(Reading reading,string suffix) {
        var box=new Box<int>(seed);reading.Id+=box.Read();reading.Name=reading.Name+suffix;return reading;
    }
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_library_roundtrip",CallingConvention=CallingConvention.Cdecl)]
    private static extern Reading RoundTrip(int token,Reading reading,string? suffix);
    public Reading Run(Handler handler,Reading reading) {
        using(var callback=NativeCallback.RegisterMarshalled<Handler>(handler))
            return RoundTrip(callback.Token,reading,"/driver"); // BREAK_LIBRARY_DRIVER
    }
    public static void Check(int value){if(value<0)throw new DriverFault("driver fault");}
    // Unreachable, deliberately outside the AOT profile: never emitted.
    public static System.Threading.Tasks.Task Unused()=>System.Threading.Tasks.Task.CompletedTask;
}
