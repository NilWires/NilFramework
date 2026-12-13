using System.Runtime.InteropServices;
using NilFramework.Interop;
namespace NilFrameworkUserApp;
public struct Packet {public int Id;public string? Text;}
public delegate Packet Rewrite(Packet value,string suffix);
public static class Program {
    [NativeMarshalling,DllImport("nilframework",EntryPoint="hex_example_call",CallingConvention=CallingConvention.Cdecl)]
    private static extern Packet Call(int token,Packet value,string suffix);
    private static Packet Receive(Packet value,string suffix) {value.Id++;value.Text=value.Text+suffix;return value;}
    public static int Main() {
        using(var callback=NativeCallback.RegisterMarshalled<Rewrite>(new Rewrite(Receive))) {
            var result=Call(callback.Token,new Packet{Id=40,Text="hello"}," C");
            return result.Id==42 && result.Text=="hello C" ? 42 : -1;
        }
    }
}
