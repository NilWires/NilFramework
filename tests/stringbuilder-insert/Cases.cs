using System;
using System.Text;
public static class InsertChecks
{
 public static int Run(){
  var text=new StringBuilder("ac");if(!ReferenceEquals(text,text.Insert(1,"b")) || text.ToString()!="abc")return 1;
  text.Insert(0,"xy",2).Insert(text.Length,'!');if(text.ToString()!="xyxyabc!")return 2;
  text.Insert(text.Length,"😀",2);if(text.ToString()!="xyxyabc!😀😀")return 3;
  text.Insert(2,(string)null,2).Insert(2,"",int.MaxValue);if(text.ToString()!="xyxyabc!😀😀")return 4;
  try{text.Insert(-1,(string)null,0);return 5;}catch(ArgumentOutOfRangeException){}
  try{text.Insert(0,"x",-1);return 6;}catch(ArgumentOutOfRangeException){}
  var bounded=new StringBuilder(4,4).Append("abcd");
  try{bounded.Insert(2,"e");return 7;}catch(ArgumentOutOfRangeException){}
  if(bounded.ToString()!="abcd")return 8;
  try{bounded.Insert(0,"0123456789",int.MaxValue);return 9;}catch(OutOfMemoryException){}
  var quotes=new StringBuilder("\"quoted\"");quotes.Insert(0,"\"",1).Append('"');if(quotes.ToString()!="\"\"quoted\"\"")return 10;
  return 255;
 }
}
