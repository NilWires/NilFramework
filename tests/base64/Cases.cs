using System;using System.Text;
namespace Base64Tests;
public static class Cases {
 static uint Fold(uint hash,uint value)=>unchecked((hash^value)*16777619U);
 static uint Text(uint hash,string value){foreach(char c in value)hash=Fold(hash,c);return Fold(hash,0xffffffffU);}
 public static int RoundTrips(){uint hash=2166136261;
  for(int length=0;length<180;length++){
   byte[] data=new byte[length];for(int i=0;i<length;i++)data[i]=unchecked((byte)(i*37+length*13));
   for(int option=0;option<2;option++){
    string text=Convert.ToBase64String(data,(Base64FormattingOptions)option);hash=Text(hash,text);byte[] decoded=Convert.FromBase64String(text);if(decoded.Length!=length)return 1;for(int i=0;i<length;i++)if(decoded[i]!=data[i])return 2;
    GC.Collect();
   }
   int count=length/2;hash=Text(hash,Convert.ToBase64String(data,length-count,count,Base64FormattingOptions.InsertLineBreaks));
  }
  return unchecked((int)hash);
 }
 public static int Errors(){string[] inputs={""," ","\t\r\n","Zg==","Zh==","Zm8=","Zm9=","Zm9v","Zg= ="," Z g = = ","A","AA","AAA","=AAA","A===","====","AA=A","AA==A","AA===","Zg==\0","Zg==\v","Zg==\f","Zg==\u00a0","Zg==\u2000","???=","!!!!","éééé","-___","AAAA=","AAAA====","AAA=AA=="};uint hash=2166136261;
  foreach(var text in inputs){try{var data=Convert.FromBase64String(text);hash=Fold(hash,(uint)data.Length);foreach(byte b in data)hash=Fold(hash,b);}catch(FormatException){hash=Fold(hash,0xffff0000U);}GC.Collect();}
  int errors=0;try{Convert.FromBase64String(null);}catch(ArgumentNullException){errors++;}try{Convert.ToBase64String(null);}catch(ArgumentNullException){errors++;}try{Convert.ToBase64String(new byte[1],-1,1);}catch(ArgumentOutOfRangeException){errors++;}try{Convert.ToBase64String(new byte[1],0,2);}catch(ArgumentOutOfRangeException){errors++;}try{Convert.ToBase64String(new byte[1],(Base64FormattingOptions)2);}catch(ArgumentException){errors++;}
  return errors==5?unchecked((int)hash):1;
 }
 public static int Builder(){var value=new StringBuilder();value.Append("abcdef",1,3).Append((string)null,0,0);return value.ToString()=="bcd"&&"bcd".Equals((object)value.ToString())&&!"bcd".Equals((object)3)&&!"bcd".Equals((object)null)?255:1;}
}
