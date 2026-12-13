using System;
using System.Threading;
using NilFramework.Scheduling;
using NilFramework.Diagnostics;
public static class HttpSampleWrapper
{
 public static int Run()
 {
  if(!NilFramework.Hardware.SystemClock.TrySynchronize())return 90;
  DebugLog.Clear();bool boundary=false;
  try{HttpWebRequestSample.Program.Main();}
  catch(NotSupportedException error){if(error.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}
  catch(Exception error){while(error.InnerException!=null)error=error.InnerException;
#if SSL_SAMPLE_REJECT_CERT
   if(error is System.Security.Cryptography.CryptographicException)boundary=true;else throw;
#else
   throw new Exception(error.Message+" | "+error.StackTrace,error);
#endif
  }
  if(!boundary)return 100+(int)nanoFramework.Networking.NetworkHelper.Status;
#if DEBUG
  var chars=new char[1024];int count=DebugLog.Read(chars,0,chars.Length);var text=new string(chars,0,count);
#if SSL_SAMPLE_REJECT_CERT
  if(text.Contains("hello world") || text.Contains("Read 11 bytes"))return 2;
#else
  if(!text.Contains("hello world") || !text.Contains("Read 11 bytes"))return 2;
#endif
#endif
  Thread.Sleep(60001);Scheduler.RunOnce();return 255;
 }
}
