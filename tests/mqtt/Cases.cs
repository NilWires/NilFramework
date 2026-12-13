using System;
using System.Runtime.InteropServices;
using System.Text;
using nanoFramework.M2Mqtt;
using nanoFramework.M2Mqtt.Exceptions;
using nanoFramework.M2Mqtt.Messages;
using NilFramework.Scheduling;
namespace MqttTests;
public static class Cases {
 const int Connects=0,Subscribes=1,Publishes=2,Pubacks=3,Pubrecs=4,Pubcomps=5,Pings=6,Disconnects=7,Pubrels=8,Errors=9,Duplicates=10,Unsubscribes=11,ConnectFlags=12,KeepAlive=13,Open=14;
 const int ConnackCode=0,DropAcks=1,SilentPing=2,SilentConnect=3,RefuseTcp=4;
 [DllImport("nilframework",EntryPoint="mqtt_model_count",CallingConvention=CallingConvention.Cdecl)]static extern int Count(int kind);
 [DllImport("nilframework",EntryPoint="mqtt_model_set",CallingConvention=CallingConvention.Cdecl)]static extern void Set(int key,int value);
 [DllImport("nilframework",EntryPoint="mqtt_model_reset",CallingConvention=CallingConvention.Cdecl)]static extern void Reset();
 [DllImport("nilframework",EntryPoint="mqtt_model_deliver",CallingConvention=CallingConvention.Cdecl)]static extern void Deliver(int qos,int twice);
 [DllImport("nilframework",EntryPoint="mqtt_model_close",CallingConvention=CallingConvention.Cdecl)]static extern void PeerCloses();
 static int received,published,failed,subscribed,unsubscribed,closed,wrong;
 static ushort lastPublished;static MqttQoSLevel[] granted;
 static void Received(object sender,MqttMsgPublishEventArgs e){if(e.Topic!="model/in" || Encoding.UTF8.GetString(e.Message)!="hello")wrong++;received++;}
 static void Published(object sender,MqttMsgPublishedEventArgs e){lastPublished=e.MessageId;if(e.IsPublished)published++;else failed++;}
 static void Subscribed(object sender,MqttMsgSubscribedEventArgs e){granted=e.GrantedQoSLevels;subscribed++;}
 static void Unsubscribed(object sender,MqttMsgUnsubscribedEventArgs e){unsubscribed++;}
 static void Closed(object sender,EventArgs e){closed++;}
 static long Milliseconds=>Scheduler.NowTicks/TimeSpan.TicksPerMillisecond;
 static void Drive(int milliseconds){long start=Milliseconds;while(Milliseconds-start<milliseconds)Scheduler.RunOnce();}
 static MqttClient Client(){
  Reset();received=published=failed=subscribed=unsubscribed=closed=wrong=0;granted=null;
  var client=new MqttClient("192.0.2.7");
  client.MqttMsgPublishReceived+=Received;client.MqttMsgPublished+=Published;client.MqttMsgSubscribed+=Subscribed;client.MqttMsgUnsubscribed+=Unsubscribed;client.ConnectionClosed+=Closed;
  return client;
 }
 static readonly byte[] payload=Encoding.UTF8.GetBytes("payload");
 public static int Session(){
  var client=Client();
  if(client.Connect("model-client","user","secret",true,30)!=MqttReasonCode.Success || !client.IsConnected || client.ClientId!="model-client")return 1;
  // Clean session, user name and password; 30 s of keep-alive.
  if(Count(Connects)!=1 || Count(ConnectFlags)!=0xC2 || Count(KeepAlive)!=30)return 2;
  ushort id=client.Subscribe(new[]{"model/in","denied"},new[]{MqttQoSLevel.AtLeastOnce,MqttQoSLevel.ExactlyOnce});
  Drive(500);
  if(id==0 || subscribed!=1 || granted==null || granted.Length!=2 || granted[0]!=MqttQoSLevel.AtLeastOnce || granted[1]!=MqttQoSLevel.GrantedFailure)return 3;
  Deliver(0,0);Drive(500);if(received!=1)return 4;
  Deliver(1,0);Drive(500);if(received!=2 || Count(Pubacks)!=1)return 5;
  // A QoS 2 message that the broker sends twice is delivered once and completed once.
  Deliver(2,1);Drive(1000);if(received!=3 || Count(Pubrecs)!=2 || Count(Pubcomps)!=2 || wrong!=0)return 6;
  ushort first=client.Publish("model/out",payload);
  if(published!=0)return 7;
  Drive(200);if(published!=1 || lastPublished!=first)return 8;
  ushort second=client.Publish("model/out",payload,null,null,MqttQoSLevel.AtLeastOnce,false);
  Drive(500);if(published!=2 || lastPublished!=second || second==first)return 9;
  ushort third=client.Publish("model/out",payload,null,null,MqttQoSLevel.ExactlyOnce,false);
  Drive(1000);if(published!=3 || lastPublished!=third || Count(Pubrels)!=1 || Count(Publishes)!=3 || Count(Duplicates)!=0 || failed!=0)return 10;
  client.Unsubscribe(new[]{"model/in"});Drive(500);if(unsubscribed!=1 || Count(Unsubscribes)!=1)return 11;
  client.Disconnect();
  if(client.IsConnected || closed!=1 || Count(Disconnects)!=1 || Count(Open)!=0 || client.LastError!=null)return 12;
  client.Disconnect();client.Dispose();if(closed!=1)return 13;
  // The same object connects again, without credentials.
  if(client.Connect("model-client")!=MqttReasonCode.Success || Count(ConnectFlags)!=2 || Count(KeepAlive)!=60)return 14;
  client.Dispose();if(closed!=2)return 15;
  return 255;
 }
 public static int Refusals(){
  var client=Client();Set(ConnackCode,5);
  if(client.Connect("model-client")!=MqttReasonCode.ConnectionRefusedNotAuthorized || client.IsConnected || Count(Open)!=0 || closed!=0)return 1;
  Reset();Set(RefuseTcp,1);
  try{client.Connect("model-client");return 2;}catch(MqttConnectionException e){if(!(e.InnerException is System.Net.Sockets.SocketException) || Count(Open)!=0)return 3;}
  // A broker that accepts the connection and never answers: 30 s.
  Reset();Set(SilentConnect,1);long start=Milliseconds;
  try{client.Connect("model-client");return 4;}catch(MqttCommunicationException){}
  long waited=Milliseconds-start;if(waited<30000 || waited>31000 || Count(Open)!=0 || client.IsConnected)return 5;
  try{client.Publish("model/out",payload);return 6;}catch(MqttCommunicationException){}
  try{client.Subscribe(new[]{"a"},new[]{MqttQoSLevel.AtMostOnce});return 7;}catch(MqttCommunicationException){}
  try{client.Publish("model/#",payload);return 8;}catch(ArgumentException){}
  try{client.Publish("model/out",payload,"text/plain");return 9;}catch(NotSupportedException){}
  try{client.Subscribe(new[]{"a","b"},new[]{MqttQoSLevel.AtMostOnce});return 10;}catch(ArgumentException){}
  client.ProtocolVersion=MqttProtocolVersion.Version_5;
  try{client.Connect("model-client");return 11;}catch(NotSupportedException){}
  try{new MqttClient("192.0.2.7",8883,true,null,null,MqttSslProtocols.TLSv1_2);return 12;}catch(ArgumentNullException){}
  try{new MqttClient("");return 13;}catch(ArgumentException){}
  Reset();client.ProtocolVersion=MqttProtocolVersion.Version_3_1_1;
  if(client.Connect("model-client")!=MqttReasonCode.Success)return 14;
  try{client.Connect("model-client");return 15;}catch(InvalidOperationException){}
  client.Dispose();
  return 255;
 }
 public static int Recovery(){
  var client=Client();
  if(client.Connect("model-client",null,null,true,0)!=MqttReasonCode.Success)return 1;
  // The first acknowledgement is lost: the message goes again after 10 s, marked as a duplicate.
  Set(DropAcks,1);client.Publish("model/out",payload,null,null,MqttQoSLevel.AtLeastOnce,false);
  Drive(9000);if(published!=0 || Count(Publishes)!=1)return 2;
  Drive(2000);if(published!=1 || Count(Publishes)!=2 || Count(Duplicates)!=1 || failed!=0)return 3;
  // Never acknowledged: reported as not published after three attempts.
  Reset();Set(DropAcks,9);client.Publish("model/out",payload,null,null,MqttQoSLevel.ExactlyOnce,false);
  Drive(29000);if(failed!=0)return 4;
  Drive(2000);if(failed!=1 || published!=1 || Count(Publishes)!=3 || Count(Duplicates)!=2 || !client.IsConnected)return 5;
  // Without keep-alive nothing was sent meanwhile.
  if(Count(Pings)!=0)return 6;
  client.Disconnect();
  // Keep-alive of 2 s: a request after 2 s of silence, and again 2 s after the last one.
  client=Client();
  if(client.Connect("model-client",null,null,true,2)!=MqttReasonCode.Success)return 7;
  Drive(5000);if(Count(Pings)!=2 || !client.IsConnected || closed!=0)return 8;
  // The broker stops answering: the connection is given up one period after the request.
  Set(SilentPing,1);long start=Milliseconds;
  while(client.IsConnected && Milliseconds-start<10000)Scheduler.RunOnce();
  long waited=Milliseconds-start;
  if(client.IsConnected || closed!=1 || !(client.LastError is TimeoutException) || waited<2000 || waited>4500 || Count(Open)!=0)return 9;
  // The broker closes the connection: unacknowledged messages are reported, then the end.
  client=Client();
  if(client.Connect("model-client")!=MqttReasonCode.Success)return 10;
  Set(DropAcks,1);client.Publish("model/out",payload,null,null,MqttQoSLevel.AtLeastOnce,false);
  Drive(200);PeerCloses();Drive(200);
  if(client.IsConnected || closed!=1 || failed!=1 || published!=0 || client.LastError==null || Count(Open)!=0)return 11;
  // And the client can connect again.
  Reset();if(client.Connect("model-client")!=MqttReasonCode.Success || closed!=1)return 12;
  client.Dispose();if(closed!=2)return 13;
  return 255;
 }
}
