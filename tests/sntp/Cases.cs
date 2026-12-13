using System;
using System.Runtime.InteropServices;
using System.Threading;
using nanoFramework.Networking;
using NilFramework.Scheduling;
namespace SntpTests;
public static class Cases {
 const int Silent=0,Good=1,WrongOrigin=2,Refusal=3,WrongPort=4,Short=5,WrongMode=6,NoTime=7,StaleThenGood=8;
 [DllImport("nilframework",EntryPoint="sntp_model_server",CallingConvention=CallingConvention.Cdecl)]static extern void Server(int server,int mode);
 [DllImport("nilframework",EntryPoint="sntp_model_requests",CallingConvention=CallingConvention.Cdecl)]static extern int Requests(int server);
 [DllImport("nilframework",EntryPoint="sntp_model_time",CallingConvention=CallingConvention.Cdecl)]static extern void Time(int seconds);
 [DllImport("nilframework",EntryPoint="sntp_model_clock_fails",CallingConvention=CallingConvention.Cdecl)]static extern void ClockFails(int on);
 [DllImport("nilframework",EntryPoint="sntp_model_clock_writes",CallingConvention=CallingConvention.Cdecl)]static extern int ClockWrites();
 [DllImport("nilframework",EntryPoint="sntp_model_clock",CallingConvention=CallingConvention.Cdecl)]static extern long Clock();
 [DllImport("nilframework",EntryPoint="sntp_model_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open();
 static readonly DateTime moment=new DateTime(2026,11,24,12,0,0,DateTimeKind.Utc);
 static void Prepare(DateTime served,int first,int second){
  Sntp.Stop();Sntp.Server1="192.0.2.1";Sntp.Server2="192.0.2.2";
  long seconds=(served.Ticks-new DateTime(1900,1,1).Ticks)/TimeSpan.TicksPerSecond;
  Time(unchecked((int)(uint)(seconds&0xffffffffL)));Server(1,first);Server(2,second);ClockFails(0);
  Scheduler.SetUtcNow(new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc));
 }
 // The served time has half a second of fraction; the answer arrives within milliseconds.
 static bool Near(DateTime served){long d=DateTime.UtcNow.Ticks-served.Ticks;return d>=TimeSpan.TicksPerSecond/2 && d<TimeSpan.TicksPerSecond;}
 public static int Update(){
  Prepare(moment,Good,Good);int writes=ClockWrites();
  if(!Sntp.UpdateNow() || !Near(moment) || !Sntp.IsSynchronized || Sntp.IsEnabled)return 1;
  if(ClockWrites()!=writes+1 || Requests(1)!=1 || Requests(2)!=0 || Open()!=0)return 2;
  long d=Clock()-moment.Ticks;if(d<TimeSpan.TicksPerSecond/2 || d>=TimeSpan.TicksPerSecond)return 3;
  // After 2036 the seconds of the protocol start again from zero.
  var later=new DateTime(2040,3,1,8,30,0,DateTimeKind.Utc);Prepare(later,Good,Good);
  if(!Sntp.UpdateNow() || !Near(later))return 4;
  // A clock service that refuses the value still leaves DateTime.UtcNow set.
  Prepare(moment,Good,Good);ClockFails(1);writes=ClockWrites();
  if(!Sntp.UpdateNow() || !Near(moment) || ClockWrites()!=writes)return 5;
  // An answer to another request is skipped, the right one behind it is taken.
  Prepare(moment,StaleThenGood,Silent);if(!Sntp.UpdateNow() || !Near(moment) || Requests(2)!=0)return 6;
  return 255;
 }
 static int Refused(int mode,int code){
  Prepare(moment,mode,mode);long start=Scheduler.NowTicks;
  if(Sntp.UpdateNow() || DateTime.UtcNow.Year!=2020 || Requests(1)!=1 || Requests(2)!=1 || Open()!=0)return code;
  // Three seconds for each of the two servers.
  long waited=(Scheduler.NowTicks-start)/TimeSpan.TicksPerMillisecond;if(waited<6000 || waited>7000)return code+100;
  return 0;
 }
 public static int Rejects(){
  int e;
  if((e=Refused(Silent,1))!=0 || (e=Refused(WrongOrigin,2))!=0 || (e=Refused(Refusal,3))!=0 || (e=Refused(WrongPort,4))!=0)return e;
  if((e=Refused(Short,5))!=0 || (e=Refused(WrongMode,6))!=0 || (e=Refused(NoTime,7))!=0)return e;
  // The second server is asked when the first does not answer.
  Prepare(moment,Silent,Good);if(!Sntp.UpdateNow() || !Near(moment) || Requests(1)!=1 || Requests(2)!=1)return 8;
  // A server without a name is skipped; with none there is nothing to ask.
  Prepare(moment,Good,Good);Sntp.Server1="";if(!Sntp.UpdateNow() || Requests(1)!=0 || Requests(2)!=1)return 9;
  Prepare(moment,Good,Good);Sntp.Server1=null;Sntp.Server2="";if(Sntp.UpdateNow() || Requests(1)!=0 || Requests(2)!=0)return 10;
  return 255;
 }
 static bool Pump(int milliseconds){
  long start=Scheduler.NowTicks;
  while(!Sntp.IsSynchronized || DateTime.UtcNow.Year==2020){
   if(Scheduler.NowTicks-start>(long)milliseconds*TimeSpan.TicksPerMillisecond)return false;
   Scheduler.RunOnce();
  }
  return true;
 }
 static int inside;
 public static int Periodic(){
  Prepare(moment,Good,Good);
  Sntp.Start();Sntp.Start();
  if(!Sntp.IsEnabled || !Pump(1000) || !Near(moment) || Requests(1)!=1 || Open()!=0)return 1;
  // The next request comes an hour later, not earlier.
  long start=Scheduler.NowTicks;while(Scheduler.NowTicks-start<5*TimeSpan.TicksPerSecond)Scheduler.RunOnce();
  if(Requests(1)!=1)return 2;
  // A request made while the periodic client runs keeps it running.
  if(!Sntp.UpdateNow() || !Sntp.IsEnabled || Requests(1)!=2)return 3;
  // Inside a handler the request is only scheduled.
  inside=0;
  using(var timer=new Timer(state=>{inside=Sntp.UpdateNow()?2:1;},null,1,Timeout.Infinite)){
   start=Scheduler.NowTicks;while(Requests(1)<3 && Scheduler.NowTicks-start<TimeSpan.TicksPerSecond)Scheduler.RunOnce();
   if(inside!=1 || Requests(1)!=3)return 4;
   start=Scheduler.NowTicks;while(Open()!=0 && Scheduler.NowTicks-start<TimeSpan.TicksPerSecond)Scheduler.RunOnce();
  }
  Sntp.Stop();if(Sntp.IsEnabled || Open()!=0)return 5;
  // Started before any server answers: it asks again after 2 s, then 4 s.
  Prepare(moment,Silent,Silent);Sntp.Start();
  start=Scheduler.NowTicks;while(Requests(1)<3 && Scheduler.NowTicks-start<30*TimeSpan.TicksPerSecond)Scheduler.RunOnce();
  long waited=(Scheduler.NowTicks-start)/TimeSpan.TicksPerMillisecond;
  // 6 s of unanswered requests, 2 s, 6 s, 4 s.
  if(Requests(1)!=3 || waited<18000 || waited>19000)return 6;
  Server(1,Good);if(!Pump(20000) || !Near(moment))return 7;
  Sntp.Stop();
  // Without the periodic client a handler cannot ask.
  inside=0;
  using(var timer=new Timer(state=>{try{Sntp.UpdateNow();inside=1;}catch(InvalidOperationException){inside=2;}},null,1,Timeout.Infinite)){
   start=Scheduler.NowTicks;while(inside==0 && Scheduler.NowTicks-start<TimeSpan.TicksPerSecond)Scheduler.RunOnce();
  }
  if(inside!=2 || Open()!=0)return 8;
  return 255;
 }
}
