using System;
using System.Text;
namespace System.IO;

public abstract class TextReader : IDisposable
{
 protected TextReader(){}
 public virtual int Peek()=>-1;
 public virtual int Read()=>-1;
 protected static void Validate(char[] buffer,int index,int count){
  if(buffer==null)throw new ArgumentNullException(nameof(buffer));
  if(index<0)throw new ArgumentOutOfRangeException(nameof(index));
  if(count<0)throw new ArgumentOutOfRangeException(nameof(count));
  if(index>buffer.Length || count>buffer.Length-index)throw new ArgumentException("Invalid character buffer range.");
 }
 public virtual int Read(char[] buffer,int index,int count){
  Validate(buffer,index,count);int copied=0;
  while(copied<count){int next=Read();if(next<0)break;buffer[index+copied++]=(char)next;}return copied;
 }
 public virtual int ReadBlock(char[] buffer,int index,int count){
  Validate(buffer,index,count);int copied=0;
  while(copied<count){int next=Read(buffer,index+copied,count-copied);if(next==0)break;if(next<0 || next>count-copied)throw new IOException("Invalid text reader result.");copied+=next;}return copied;
 }
 public virtual string ReadLine(){
  var text=new StringBuilder();bool any=false;
  for(;;){int next=Read();if(next<0)return any?text.ToString():null;any=true;
   if(next=='\n')return text.ToString();
   if(next=='\r'){if(Peek()=='\n')Read();return text.ToString();}text.Append((char)next);
  }
 }
 public virtual string ReadToEnd(){var text=new StringBuilder();int next;while((next=Read())>=0)text.Append((char)next);return text.ToString();}
 protected virtual void Dispose(bool disposing){}
 public void Dispose()=>Dispose(true);
 public virtual void Close()=>Dispose();
}

public class StringReader : TextReader
{
 private string text;private int position;
 public StringReader(string s){text=s??throw new ArgumentNullException(nameof(s));}
 private void Ready(){if(text==null)throw new ObjectDisposedException(nameof(StringReader));}
 public override int Peek(){Ready();return position<text.Length?text[position]:-1;}
 public override int Read(){int next=Peek();if(next>=0)position++;return next;}
 public override int Read(char[] buffer,int index,int count){Ready();Validate(buffer,index,count);int available=text.Length-position;if(count>available)count=available;for(int i=0;i<count;i++)buffer[index+i]=text[position++];return count;}
 public override string ReadToEnd(){Ready();string result=text.Substring(position);position=text.Length;return result;}
 public override int ReadBlock(char[] buffer,int index,int count){Ready();return base.ReadBlock(buffer,index,count);}
 protected override void Dispose(bool disposing){text=null;}
}
