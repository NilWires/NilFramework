using System;
using System.Text;
using NilFramework.Networking;
using nanoFramework.M2Mqtt;
using nanoFramework.M2Mqtt.Messages;
using nanoFramework.M2Mqtt.Exceptions;

// A complete in-memory frame view for the real decoders, not a socket double.
public sealed class PacketChannel : IMqttNetworkChannel
{
 readonly byte[] packet;int position;
 public PacketChannel(byte[] packet){this.packet=packet;}
 public byte Header(){return packet[position++];}
 public bool DataAvailable=>position<packet.Length;
 public bool ValidateServerCertificate{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
 public int Receive(byte[] buffer){if(buffer.Length>packet.Length-position)throw new FormatException("Truncated codec input.");for(int i=0;i<buffer.Length;i++)buffer[i]=packet[position++];return buffer.Length;}
 public int Receive(byte[] buffer,int timeout)=>Receive(buffer);
 public int Send(byte[] buffer)=>throw new NotSupportedException();
 public void Close(){}public void Connect()=>throw new NotSupportedException();public void Accept()=>throw new NotSupportedException();
}
public static class MqttCodecChecks
{
 static PacketChannel Fragment(byte[] bytes){var decoder=new MqttFrameDecoder(4096);for(int i=0;i<bytes.Length;i++)if(decoder.Push(bytes,i,1)!=1)throw new Exception("Framing consumption");if(!decoder.HasFrame)throw new Exception("Incomplete frame");return new PacketChannel(decoder.TakeFrame());}
 static bool Equal(byte[] a,byte[] b){if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
 public static int Run(){
  var version=MqttProtocolVersion.Version_3_1_1;
  var publish=new MqttMsgPublish("sensors/temp",Encoding.UTF8.GetBytes("α中😀"),false,MqttQoSLevel.AtLeastOnce,true);publish.MessageId=37;
  var channel=Fragment(publish.GetBytes(version));byte header=channel.Header();if(header!=0x33)return 1;
  var parsed=MqttMsgPublish.Parse(header,version,channel);if(parsed.Topic!="sensors/temp" || parsed.MessageId!=37 || parsed.QosLevel!=MqttQoSLevel.AtLeastOnce || !parsed.Retain || !Equal(parsed.Message,publish.Message) || channel.DataAvailable)return 2;
  channel=Fragment(new byte[]{0x20,2,0,0});var connack=MqttMsgConnack.Parse(channel.Header(),version,channel);if(connack.ReturnCode!=MqttReasonCode.Success || connack.SessionPresent || channel.DataAvailable)return 3;
  var ack=new MqttMsgPuback{MessageId=37};channel=Fragment(ack.GetBytes(version));if(MqttMsgPuback.Parse(channel.Header(),version,channel).MessageId!=37 || channel.DataAvailable)return 4;
  var rec=new MqttMsgPubrec{MessageId=37};channel=Fragment(rec.GetBytes(version));if(MqttMsgPubrec.Parse(channel.Header(),version,channel).MessageId!=37 || channel.DataAvailable)return 5;
  var rel=new MqttMsgPubrel{MessageId=37};channel=Fragment(rel.GetBytes(version));if(MqttMsgPubrel.Parse(channel.Header(),version,channel).MessageId!=37 || channel.DataAvailable)return 6;
  var comp=new MqttMsgPubcomp{MessageId=37};channel=Fragment(comp.GetBytes(version));if(MqttMsgPubcomp.Parse(channel.Header(),version,channel).MessageId!=37 || channel.DataAvailable)return 7;
  channel=Fragment(new byte[]{0xd0,0});MqttMsgPingResp.Parse(channel.Header(),version,channel);if(channel.DataAvailable)return 8;
  try{new MqttMsgPublish("bad/+",new byte[0],false,MqttQoSLevel.AtMostOnce,false).GetBytes(version);return 9;}catch(MqttClientException){}
  channel=Fragment(new byte[]{0x41,2,0,37});try{MqttMsgPuback.Parse(channel.Header(),version,channel);return 10;}catch(MqttClientException){}
  return 255;
 }
}
