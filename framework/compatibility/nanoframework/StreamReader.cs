using System;
using System.Text;
namespace System.IO;

// Serialized text reader over the existing stream/decoder contracts. This
// profile supports UTF-8 BOM detection; UTF-16/32 BOMs fail explicitly.
public class StreamReader : TextReader
{
 private Stream stream;private bool leaveOpen,detectBom;
 private byte[] bytes,preamble;private char[] characters;
 private Encoding encoding;private Decoder decoder;
 private int at,end;private bool first=true,eof,flushed,disposed;
 public StreamReader(Stream stream):this(stream,new UTF8Encoding(false),true,256,false){}
 public StreamReader(Stream stream,bool detectEncodingFromByteOrderMarks):this(stream,new UTF8Encoding(false),detectEncodingFromByteOrderMarks,256,false){}
 public StreamReader(Stream stream,Encoding encoding):this(stream,encoding,true,256,false){}
 public StreamReader(Stream stream,Encoding encoding,bool detectEncodingFromByteOrderMarks):this(stream,encoding,detectEncodingFromByteOrderMarks,256,false){}
 public StreamReader(Stream stream,Encoding encoding,bool detectEncodingFromByteOrderMarks,int bufferSize):this(stream,encoding,detectEncodingFromByteOrderMarks,bufferSize,false){}
 public StreamReader(Stream stream,Encoding encoding,bool detectEncodingFromByteOrderMarks,int bufferSize,bool leaveOpen){Initialize(stream,encoding,detectEncodingFromByteOrderMarks,bufferSize,leaveOpen);}
 private void Initialize(Stream stream,Encoding encoding,bool detectEncodingFromByteOrderMarks,int bufferSize,bool leaveOpen){
  if(stream==null)throw new ArgumentNullException(nameof(stream));
  if(encoding==null)throw new ArgumentNullException(nameof(encoding));
  if(bufferSize<=0)throw new ArgumentOutOfRangeException(nameof(bufferSize));
  if(!stream.CanRead)throw new ArgumentException("A readable stream is required.",nameof(stream));
  this.stream=stream;this.encoding=encoding;this.leaveOpen=leaveOpen;detectBom=detectEncodingFromByteOrderMarks;decoder=encoding.GetDecoder();preamble=encoding.GetPreamble();
  if(bufferSize<4)bufferSize=4;if(bufferSize<preamble.Length)bufferSize=preamble.Length;
  bytes=new byte[bufferSize];characters=new char[bufferSize];
 }
 public StreamReader(string path):this(path,new UTF8Encoding(false)){}
 public StreamReader(string path,Encoding encoding){
  if(encoding==null)throw new ArgumentNullException(nameof(encoding));
  var opened=File.OpenRead(path);try{Initialize(opened,encoding,true,256,false);}catch{opened.Dispose();throw;}
 }
 public Stream BaseStream=>stream;
 public virtual Encoding CurrentEncoding=>encoding;
 private void Ready(){if(disposed)throw new ObjectDisposedException(nameof(StreamReader));}
 private int More(int offset,int count){int n=stream.Read(bytes,offset,count);if(n<0 || n>count)throw new IOException("Invalid stream read result.");if(n==0)eof=true;return n;}
 private bool Matches(byte[] prefix,int count){if(prefix.Length==0 || count>prefix.Length)return false;for(int i=0;i<count;i++)if(bytes[i]!=prefix[i])return false;return true;}
 private bool PartialPreamble(int count){
  if(count<preamble.Length && Matches(preamble,count))return true;
  if(!detectBom || count>=4)return false;
  if(bytes[0]==0xef)return count==1 || count==2 && bytes[1]==0xbb;
  if(bytes[0]==0xff || bytes[0]==0xfe)return count==1;
  return bytes[0]==0 && (count==1 || bytes[1]==0 && (count==2 || count==3 && bytes[2]==0xfe));
 }
 private int SkipPreamble(int count){
  if(detectBom){
   if(count>=2 && (bytes[0]==0xff && bytes[1]==0xfe || bytes[0]==0xfe && bytes[1]==0xff) || count>=4 && bytes[0]==0 && bytes[1]==0 && bytes[2]==0xfe && bytes[3]==0xff)throw new NotSupportedException("UTF-16/32 BOM detection is outside the UTF-8 profile.");
   if(count>=3 && bytes[0]==0xef && bytes[1]==0xbb && bytes[2]==0xbf){if(!(encoding is UTF8Encoding)){encoding=Encoding.UTF8;decoder=encoding.GetDecoder();}return 3;}
  }
  return count>=preamble.Length && Matches(preamble,preamble.Length)?preamble.Length:0;
 }
 private bool Fill(){
  Ready();if(at<end)return true;if(flushed)return false;at=end=0;
  while(end==0 && !flushed){
   int count=eof?0:More(0,bytes.Length),offset=0;
   if(first){while(!eof && count>0 && PartialPreamble(count))count+=More(count,bytes.Length-count);offset=SkipPreamble(count);first=false;}
   int required=decoder.GetCharCount(bytes,offset,count-offset,eof);
   if(required>characters.Length)characters=new char[required];
   end=decoder.GetChars(bytes,offset,count-offset,characters,0,eof);if(eof)flushed=true;
  }
  return end>0;
 }
 public bool EndOfStream{get{Ready();return !Fill();}}
 public override int Peek()=>Fill()?characters[at]:-1;
 public override int Read(){int next=Peek();if(next>=0)at++;return next;}
 public override int Read(char[] buffer,int index,int count){
  Ready();Validate(buffer,index,count);int copied=0;
  while(copied<count && Fill()){int n=end-at;if(n>count-copied)n=count-copied;for(int i=0;i<n;i++)buffer[index+copied+i]=characters[at+i];at+=n;copied+=n;}return copied;
 }
 public override string ReadLine(){Ready();return base.ReadLine();}
 public override string ReadToEnd(){Ready();return base.ReadToEnd();}
 public override int ReadBlock(char[] buffer,int index,int count){Ready();return base.ReadBlock(buffer,index,count);}
 public void DiscardBufferedData(){Ready();at=end=0;eof=flushed=false;decoder.Reset();}
 protected override void Dispose(bool disposing){if(disposed)return;if(disposing && !leaveOpen)stream.Dispose();disposed=true;at=end=0;}
}
