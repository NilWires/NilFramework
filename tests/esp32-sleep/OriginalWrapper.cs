using System.Runtime.InteropServices;
public static class OriginalSleepWrapper {
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="sleep_original_prepare")]static extern int Prepare();
 public static int Run(){if(Prepare()!=0)return 1;Test.Program.Main();return 2;}
}
