using System;using System.Threading;using NilFramework.Scheduling;using NilFramework.Diagnostics;
public static class SslSampleWrapper {
 public static int Run(){if(!NilFramework.Hardware.SystemClock.TrySynchronize())return 90;DebugLog.Clear();bool boundary=false;try{SecureClient.Program.Main();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}
  if(!boundary)return 100+(int)nanoFramework.Networking.NetworkHelper.Status;
#if DEBUG
  var chars=new char[512];int n=DebugLog.Read(chars,0,chars.Length);var text=new string(chars,0,n);
#if SSL_SAMPLE_REJECT_CERT
  if(!text.Contains("while authenticating with the server") || text.Contains("SSL handshake OK!"))return 2;
#else
  if(text.Contains("** ") || !text.Contains("SSL handshake OK!") || !text.Contains("Read 40 bytes"))return 2;
#endif
#endif
  Thread.Sleep(60001);Scheduler.RunOnce();return 255;
 }
}
