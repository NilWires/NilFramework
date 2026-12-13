using System.Runtime.InteropServices;
namespace NilFramework.Samples.NativeProject;
public static class Program {
    [DllImport("nilframework",EntryPoint="hex_native_compute",CallingConvention=CallingConvention.Cdecl)]
    private static extern int Compute(int left,int right);
    public static int Main(){if(Compute(7,5)!=26)return 90;return Libraries.Program.Main();}
}
