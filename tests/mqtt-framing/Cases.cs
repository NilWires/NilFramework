using System;
using NilFramework.Networking;
public static class MqttFramingChecks
{
 static bool Equal(byte[] a,byte[] b){if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
 public static int Run(){
  var decoder=new MqttFrameDecoder(4096);byte[] packet=new byte[303];packet[0]=0x30;packet[1]=0xac;packet[2]=2;for(int i=3;i<packet.Length;i++)packet[i]=(byte)i;
  for(int i=0;i<packet.Length;i++){if(decoder.Push(packet,i,1)!=1 || decoder.HasFrame!=(i==packet.Length-1))return 1;}
  var first=decoder.TakeFrame();if(!Equal(first,packet) || decoder.HasFrame || decoder.HasPartialFrame || decoder.TakeFrame()!=null)return 2;
  byte[] combined=new byte[]{0xd0,0,0x20,2,0,0};if(decoder.Push(combined,0,combined.Length)!=2 || decoder.Push(combined,2,4)!=0)return 3;
  var ping=decoder.TakeFrame();if(!Equal(ping,new byte[]{0xd0,0}) || decoder.Push(combined,2,4)!=4 || !Equal(decoder.TakeFrame(),new byte[]{0x20,2,0,0}))return 4;
  if(!Equal(first,packet))return 5;
  decoder.Push(new byte[]{0x30,2,65},0,3);try{decoder.CompleteInput();return 6;}catch(FormatException){}
  if(!decoder.IsFaulted)return 7;try{decoder.Push(combined,0,2);return 8;}catch(InvalidOperationException){}
  decoder.Reset();if(decoder.IsFaulted || decoder.HasPartialFrame)return 9;decoder.CompleteInput();
  foreach(var invalid in new byte[][]{new byte[]{0x30,0x80,0},new byte[]{0x30,0xff,0xff,0xff,0xff},new byte[]{0,0}}){
   try{decoder.Push(invalid,0,invalid.Length);return 10;}catch(FormatException){}decoder.Reset();
  }
  var small=new MqttFrameDecoder(2);try{small.Push(new byte[]{0x30,1},0,2);return 11;}catch(FormatException){}small.Reset();
  if(small.Push(new byte[]{0xd0,0},0,2)!=2 || !small.HasFrame)return 12;small.CompleteInput();small.TakeFrame();
  try{decoder.Push(packet,-1,1);return 13;}catch(ArgumentOutOfRangeException){}
  try{decoder.Push(packet,packet.Length,1);return 14;}catch(ArgumentException){}
  try{decoder.Push(null,0,0);return 15;}catch(ArgumentNullException){}
  if(decoder.Push(packet,0,0)!=0 || decoder.HasPartialFrame)return 16;
  // An incomplete length varint is truncated too, and reset restores usability.
  decoder.Push(new byte[]{0x30,0x80},0,2);try{decoder.CompleteInput();return 17;}catch(FormatException){}decoder.Reset();
  if(decoder.Push(combined,0,2)!=2 || !decoder.HasFrame)return 18;decoder.TakeFrame();
  return 255;
 }
 public static int Oom(){
  var decoder=new MqttFrameDecoder(1000004);
  try{decoder.Push(new byte[]{0x30,0xc0,0x84,0x3d},0,4);return 1;}catch(OutOfMemoryException){}
  if(!decoder.IsFaulted || decoder.HasFrame || decoder.HasPartialFrame)return 2;
  decoder.Reset();if(decoder.Push(new byte[]{0xd0,0},0,2)!=2 || !decoder.HasFrame)return 3;
  return Equal(decoder.TakeFrame(),new byte[]{0xd0,0})?255:4;
 }
}
