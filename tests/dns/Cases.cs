using System;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using NilFramework.Scheduling;
namespace DnsTests;
public static class Cases {
 // 0: waiting lookups made, 1: a waiting lookup's result not yet freed, 2: questions put to the
 // resolver that does not wait, 3: such questions still open.
 [DllImport("nilframework",EntryPoint="dns_model_state",CallingConvention=CallingConvention.Cdecl)]static extern int State(int field);
 [DllImport("nilframework",EntryPoint="dns_model_post_fails",CallingConvention=CallingConvention.Cdecl)]static extern void PostFails(int on);
 // A lookup made inside a scheduler callback waits in the native call.
 static int inside;static int which;
 static void Run(object state){inside=which==0?WaitingResolve():WaitingErrors();}
 static int Inside(int selected){
  which=selected;inside=-1;var timer=new Timer(Run,null,0,Timeout.Infinite);
  for(int i=0;i<1000 && inside==-1;i++)Scheduler.RunOnce();
  timer.Dispose();return inside;
 }
 static void Throw(object state){throw new InvalidOperationException("from a timer");}
 public static int Resolve(){
  int result=Inside(0);if(result!=255)return result;
  // Outside a callback the lookup does not wait: one question for IPv4 and one for IPv6.
  int waiting=State(0),questions=State(2);
  var entry=Dns.GetHostEntry("model.test");GC.Collect();
  if(entry.HostName!="model.test" || entry.AddressList.Length!=2 || State(0)!=waiting || State(2)!=questions+2 || State(3)!=0)return 20;
  if(entry.AddressList[0].ToString()!="192.0.2.20" || entry.AddressList[1].ToString()!="fe80::20")return 21;
  if(Dns.GetHostAddresses("cached.test").Length!=2 || State(2)!=questions+4)return 22;
  var one=Dns.GetHostAddresses("ipv4.test");if(one.Length!=1 || one[0].ToString()!="192.0.2.20")return 23;
  if(Dns.GetHostEntry("127.0.0.1").AddressList.Length!=1 || State(2)!=questions+6 || State(0)!=waiting)return 24;
  // A timer that throws while the lookup waits takes the caller out of it. Until the resolver
  // has answered that lookup, the next one waits in the native call; afterwards none does.
  var thrower=new Timer(Throw,null,0,Timeout.Infinite);
  try{Dns.GetHostAddresses("model.test");return 25;}catch(InvalidOperationException){}
  thrower.Dispose();
  if(State(3)==0 && State(2)!=questions+6)return 26;
  var second=Dns.GetHostAddresses("model.test");if(second.Length!=2 || second[1].ToString()!="fe80::20%9" || State(0)!=waiting+1)return 27;
  for(int i=0;i<4 && State(3)!=0;i++)Dns.GetHostAddresses("model.test");
  if(State(3)!=0)return 28;
  waiting=State(0);var third=Dns.GetHostAddresses("model.test");if(third.Length!=2 || third[1].ToString()!="fe80::20" || State(0)!=waiting)return 29;
  return 255;
 }
 public static int Errors(){
  int result=Inside(1);if(result!=255)return result;
  int waiting=State(0);
  try{Dns.GetHostEntry("missing.test");return 20;}catch(SocketException e){if(e.ErrorCode!=11003)return 21;}
  try{Dns.GetHostEntry("failure.test");return 22;}catch(SocketException e){if(e.ErrorCode!=10055)return 23;}
  PostFails(1);
  try{Dns.GetHostEntry("model.test");PostFails(0);return 24;}catch(SocketException e){PostFails(0);if(e.ErrorCode!=10055)return 25;}
  if(State(0)!=waiting || State(3)!=0)return 26;
  return Dns.GetHostAddresses("model.test").Length==2 && State(0)==waiting?255:27;
 }
 static int WaitingResolve(){int before=State(0);var literal=Dns.GetHostEntry("127.0.0.1");if(literal.AddressList.Length!=1 || State(0)!=before)return 1;
  var entry=Dns.GetHostEntry("model.test");GC.Collect();if(entry.HostName!="model.test" || entry.Aliases.Length!=0 || entry.AddressList.Length!=2)return 2;
  if(entry.AddressList[0].ToString()!="192.0.2.20" || entry.AddressList[1].ToString()!="fe80::20%9" || State(1)!=0)return 3;
  var many=Dns.GetHostAddresses("many.test");if(many.Length!=8 || State(1)!=0)return 4;return 255;
 }
 static int WaitingErrors(){
  try{Dns.GetHostEntry("missing.test");return 1;}catch(SocketException e){if(e.ErrorCode!=11001)return 2;}
  try{Dns.GetHostEntry("malformed.test");return 3;}catch(SocketException e){if(e.ErrorCode!=11001)return 4;}
  try{Dns.GetHostEntry("failure.test");return 5;}catch(SocketException e){if(e.ErrorCode!=10055)return 6;}
  int calls=State(0);
  try{Dns.GetHostEntry(null);return 7;}catch(ArgumentNullException){}
  try{Dns.GetHostEntry("bad\0name");return 8;}catch(ArgumentException){}
  try{Dns.GetHostEntry(new string('a',254));return 9;}catch(ArgumentOutOfRangeException){}
  try{Dns.GetHostEntry("");return 10;}catch(NotSupportedException){}
  if(State(0)!=calls || State(1)!=0)return 11;return Dns.GetHostAddresses("model.test").Length==2?255:12;
 }
 public static int Unavailable(){if(Dns.GetHostAddresses("::1")[0].ToString()!="::1")return 1;try{Dns.GetHostEntry("model.test");return 2;}catch(NotSupportedException){}return 255;}
}
