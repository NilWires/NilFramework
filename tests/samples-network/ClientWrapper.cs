using System;using System.Threading;using NilFramework.Scheduling;using NilFramework.Diagnostics;
public static class ClientWrapper {
 public static int Run(){DebugLog.Clear();bool boundary=false;try{SecureClient.Program.Main();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}
  if(!boundary)return 1;
#if DEBUG
  var chars=new char[512];int n=DebugLog.Read(chars,0,chars.Length);var text=new string(chars,0,n);if(text.Contains("exception") || !text.Contains("Read 40 bytes"))return 2;
#endif
  // Original Main retains its 60-second CTS timer. Let it expire through the
  // real scheduler before checking repeated-entry resource stability.
  Thread.Sleep(60001);Scheduler.RunOnce();return 255;
 }
}