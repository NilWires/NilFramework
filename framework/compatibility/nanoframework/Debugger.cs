using System;using System.Runtime.InteropServices;
namespace System.Diagnostics;
public static class Debugger {
 public static bool IsAttached {get{int state=Attached();if(state<0)throw new InvalidOperationException("Debug agent state failed.");return state==1;}}
 [DllImport("nilframework",EntryPoint="hex_debugger_attached",CallingConvention=CallingConvention.Cdecl)]static extern int Attached();
}
