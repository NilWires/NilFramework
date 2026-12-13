using System;
namespace DateFormatTests;
public static class Cases {
 public static int DefaultOnly(){uint hash=2166136261;foreach(long ticks in new[]{0L,1L,636554100301234567L,638448479999999999L,3155378975999999999L}){var value=new DateTime(ticks,DateTimeKind.Utc);object boxed=value;GC.Collect();hash=Mix(hash,value.ToString());hash=Mix(hash,boxed.ToString());}return unchecked((int)hash);}
 public static int NumberInfo(){var info=System.Globalization.NumberFormatInfo.CurrentInfo;if(info.PositiveSign!="+" || info.NegativeSign!="-" || info.NumberDecimalSeparator!="." || info.NumberGroupSeparator!=",")return 1;var groups=info.NumberGroupSizes;if(groups.Length!=1 || groups[0]!=3)return 2;groups[0]=9;GC.Collect();if(info.NumberGroupSizes[0]!=3)return 3;return 255;}
 private static uint Mix(uint hash,string text){foreach(char c in text)hash=unchecked((hash^c)*16777619);return unchecked((hash^0xffff)*16777619);}
 public static int Standard(){uint hash=2166136261;long[] times={0,1,636554100301234567L,638448479999999999L,3155378975999999999L};string[] formats={null,"","d","D","f","F","g","G","m","M","o","O","r","R","s","t","T","u","U","y","Y"};foreach(long ticks in times){var value=new DateTime(ticks,DateTimeKind.Utc);foreach(string format in formats){hash=Mix(hash,value.ToString(format));GC.Collect();}object boxed=value;hash=Mix(hash,boxed.ToString());hash=Mix(hash,value.ToString());}return unchecked((int)hash);}
 public static int Custom(){uint hash=2166136261;string[] formats={"yyyy-MM-dd HH:mm:ss.fffffff","ddd, d MMM yy","h hh H HH m mm s ss t tt","'Relay' yyyy\\/MM\\/dd","%d %M %y","yy yyy yyyy yyyyy","dd MMMM yyyy 'at' hh:mm tt","'it\\'s' HH:mm:ss","HH':'mm':'ss'.'fff"};foreach(long ticks in new[]{0L,1L,636554100301234567L,3155378975999999999L})foreach(string format in formats){hash=Mix(hash,new DateTime(ticks,DateTimeKind.Utc).ToString(format));GC.Collect();}return unchecked((int)hash);}
 public static int Info(){var info=System.Globalization.DateTimeFormatInfo.CurrentInfo;int bits=0;if(info.AMDesignator=="AM" && info.PMDesignator=="PM" && info.DateSeparator=="/" && info.TimeSeparator==":")bits|=1;if(info.ShortDatePattern=="MM/dd/yyyy" && info.ShortTimePattern=="HH:mm")bits|=2;if(info.LongDatePattern=="dddd, dd MMMM yyyy" && info.LongTimePattern=="HH:mm:ss")bits|=4;if(info.SortableDateTimePattern=="yyyy'-'MM'-'dd'T'HH':'mm':'ss" && info.YearMonthPattern=="yyyy MMMM")bits|=8;var months=info.MonthNames;months[0]="changed";GC.Collect();if(info.MonthNames[0]=="January" && info.MonthNames.Length==13 && info.MonthNames[12]=="")bits|=16;var days=info.DayNames;days[0]="changed";if(info.DayNames[0]=="Sunday" && info.AbbreviatedDayNames[6]=="Sat")bits|=32;if(info.AbbreviatedMonthNames[11]=="Dec" && info.AbbreviatedMonthNames[12]=="")bits|=64;if(info.MonthDayPattern=="MMMM dd" && info.FullDateTimePattern=="dddd, dd MMMM yyyy HH:mm:ss")bits|=128;return bits;}
 public static int CustomErrors(){int bits=0;int seen=0;foreach(string format in new[]{"Q","%","%%","\\","'unterminated","ffffffff","yyyy-\"unterminated"}){try{new DateTime(0).ToString(format);}catch(FormatException){seen++;}}if(seen==7)bits|=1;return bits==1?255:1;}
 public static int Values(){uint hash=2166136261;
  long[] times={0,1,864000000000,636554100300000000,638448479999999999,3155378975999999999};
  foreach(long time in times)foreach(DateTimeKind kind in new[]{DateTimeKind.Utc,DateTimeKind.Local,DateTimeKind.Unspecified})foreach(string format in new[]{"u","s"}){
   string text=new DateTime(time,kind).ToString(format);foreach(char c in text)hash=unchecked((hash^c)*16777619);GC.Collect();
  }
  return unchecked((int)hash);
 }
 public static int Errors(){try{new DateTime(0).ToString("Q");return 1;}catch(FormatException){return 255;}}
}
