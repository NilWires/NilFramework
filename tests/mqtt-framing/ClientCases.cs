using System;
using System.Text;
using System.Runtime.InteropServices;
using NilFramework.Scheduling;
using nanoFramework.M2Mqtt;
using nanoFramework.M2Mqtt.Messages;
public static class MqttClientChecks
{
 [DllImport("nilframework",EntryPoint="mqtt_receive_advance",CallingConvention=CallingConvention.Cdecl)]static extern void Advance(int milliseconds);
 static int received,subscribed,published;
 static void Received(object sender,MqttMsgPublishEventArgs args){if(args.Topic!="model/in" || Encoding.UTF8.GetString(args.Message)!="hello")throw new Exception("Unexpected MQTT delivery.");received++;}
 static void Subscribed(object sender,MqttMsgSubscribedEventArgs args){if(args.MessageId==0)throw new Exception("Missing subscription identifier.");subscribed++;}
 static void Published(object sender,MqttMsgPublishedEventArgs args){if(!args.IsPublished)throw new Exception("Publish was not acknowledged.");published++;}
 static void Drive(int count){for(int i=0;i<count;i++){Advance(10);Scheduler.RunOnce();}}
 public static int Run(){
  received=subscribed=published=0;
  using(var client=new MqttClient("127.0.0.1")){
   client.MqttMsgPublishReceived+=Received;client.MqttMsgSubscribed+=Subscribed;client.MqttMsgPublished+=Published;
   if(client.Connect("nilframework-model",null,null,true,1)!=MqttReasonCode.Success || !client.IsConnected)return 1;
   client.Subscribe(new[]{"model/in"},new[]{MqttQoSLevel.AtMostOnce});
   client.Publish("model/out",Encoding.UTF8.GetBytes("payload"),null,null,MqttQoSLevel.AtLeastOnce,false);
   Drive(40);if(received!=1 || subscribed!=1 || published!=1)return 2;
   Drive(120);if(!client.IsConnected)return 3;
   client.Disconnect();Drive(10);if(client.IsConnected)return 4;
  }
  Drive(10);return 255;
 }
}
