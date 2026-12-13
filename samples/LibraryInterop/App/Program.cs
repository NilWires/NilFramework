using System.Runtime.InteropServices;
using NilFramework.Interop;
namespace NilFramework.Samples.Libraries;
public sealed class Receiver {
    public Reading Apply(Reading reading,string? suffix) {
        var copy=new Box<Reading>(reading);reading=copy.Read();reading.Id+=10;
        reading.Name=reading.Name+suffix+"/app";reading.Value*=2;Program.Collect();
        return reading; // BREAK_LIBRARY_CALLBACK
    }
}
public static class Program {
    [DllImport("nilframework",EntryPoint="hex_library_collect",CallingConvention=CallingConvention.Cdecl)]public static extern int Collect();
    [NativeExport("hex_library_export")]
    public static Reading Export(Reading reading,string? suffix) {
        reading.Id+=2;reading.Name=reading.Name+suffix+"/export";reading.Value+=1;Collect();return reading;
    }
    public static int Main() {
        var device=new Device();BaseDevice baseDevice=device;ITransformer transformer=device;
        if(baseDevice.Tag()!=14)return 1;
        var input=new Reading{Id=7,Name="μ\0🌍",Value=1.25};
        var transformed=transformer.Transform(input,"!");
        if(transformed.Id!=12 || transformed.Name!="μ\0🌍!")return 2;
        var receiver=new Receiver();var result=device.Run(new Handler(receiver.Apply),input);
        Collect();
        if(result.Id!=20 || result.Name!="μ\0🌍/driver/app/driver/export" || result.Value!=3.5)return 3;
        int checks=0;
        try{Device.Check(-1);}catch(DriverFault e){if(e.Message=="driver fault")checks=255;}
        return checks; // BREAK_LIBRARY_RESULT
    }
}
