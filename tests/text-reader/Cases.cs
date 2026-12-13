using System;
using System.IO;
using System.Text;

public sealed class ShortStream : Stream
{
 readonly byte[] bytes;int at;public int Closes;public bool FailClose;
 public ShortStream(byte[] bytes){this.bytes=bytes;}
 public override bool CanRead=>Closes==0;public override bool CanWrite=>false;public override bool CanSeek=>false;
 public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
 public override int Read(byte[] buffer,int offset,int count){if(count==0 || at==bytes.Length)return 0;buffer[offset]=bytes[at++];return 1;}
 public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
 public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Flush(){}
 protected override void Dispose(bool disposing){if(FailClose){FailClose=false;throw new IOException("close");}Closes++;}
}
public static class TextReaderChecks
{
 public static int Run()
 {
  var raw=new ShortStream(Encoding.UTF8.GetBytes("\ufeffα中😀\r\n\nlast\r"));
  var reader=new StreamReader(raw,new UTF8Encoding(false,true),true,1,true);
  if(reader.Peek()!='α' || reader.Peek()!='α' || reader.EndOfStream)return 1;
  if(reader.ReadLine()!="α中😀" || reader.ReadLine()!="" || reader.ReadLine()!="last" || reader.ReadLine()!=null || !reader.EndOfStream || reader.Read()!=-1)return 2;
  reader.Dispose();reader.Dispose();if(raw.Closes!=0)return 3;
  try{reader.Peek();return 4;}catch(ObjectDisposedException){}
  try{reader.ReadBlock(new char[0],0,0);return 5;}catch(ObjectDisposedException){}
  using(var strict=new StreamReader(new ShortStream(new byte[]{0xe2,0x82}),new UTF8Encoding(false,true))){try{strict.ReadToEnd();return 6;}catch(DecoderFallbackException){}}
  using(var replacement=new StreamReader(new ShortStream(new byte[]{0xc2}))){if(replacement.ReadToEnd()!="\ufffd")return 7;}
  using(var bom=new StreamReader(new ShortStream(new byte[]{0xef,0xbb,0xbf,65}),new UTF8Encoding(true),false)){if(bom.ReadToEnd()!="A")return 8;}
  using(var retained=new StreamReader(new ShortStream(new byte[]{0xef,0xbb,0xbf,65}),new UTF8Encoding(false),false)){if(retained.ReadToEnd()!="\ufeffA")return 9;}
  using(var unsupported=new StreamReader(new ShortStream(new byte[]{0xff,0xfe,65,0}))){try{unsupported.Read();return 10;}catch(NotSupportedException){}}
  var owned=new ShortStream(new byte[]{65});var owner=new StreamReader(owned);owned.FailClose=true;try{owner.Dispose();return 11;}catch(IOException){}owner.Dispose();owner.Dispose();if(owned.Closes!=1)return 12;
  using(var empty=new StreamReader(new ShortStream(new byte[0]))){if(!empty.EndOfStream || empty.ReadToEnd()!="" || empty.ReadLine()!=null)return 13;}
  using(var text=new StringReader("a\rb\nc\r\n")){if(text.ReadLine()!="a" || text.ReadLine()!="b" || text.ReadLine()!="c" || text.ReadLine()!=null)return 14;}
  using(var memory=new MemoryStream(Encoding.UTF8.GetBytes("abc")))using(var buffered=new StreamReader(memory,new UTF8Encoding(false),false,4,true)){
   if(buffered.Peek()!='a')return 15;memory.Position=0;buffered.DiscardBufferedData();var chars=new char[]{'!','!','!','!','!'};
   if(buffered.Read(chars,1,0)!=0 || buffered.ReadBlock(chars,1,3)!=3 || new string(chars)!="!abc!")return 16;
   try{buffered.Read(chars,4,2);return 17;}catch(ArgumentException){}
   try{buffered.Read(null,0,1);return 18;}catch(ArgumentNullException){}
  }
  try{new StreamReader((Stream)null);return 19;}catch(ArgumentNullException){}
  try{new StreamReader(new ShortStream(new byte[0]),new UTF8Encoding(),true,0);return 20;}catch(ArgumentOutOfRangeException){}
  return 255;
 }
}
