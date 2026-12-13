using System;
namespace StringAlgorithmTests;
public static class Cases {
 public static int SplitOptions(){
#if STRING_ORACLE || BINARY_STRING_PROFILE
  int hash=17;string[] texts={""," ",",,,","a,,b,","  a , , b  , c ","\tЖ\u2000x\r\n","a\0b\0"};char[][] separators={null,new char[0],new[]{','},new[]{' '},new[]{'\0'}};int[] counts={-1,0,1,2,3,int.MaxValue};int[] options={0,1,2,3,4,-1};
  foreach(string text in texts)foreach(char[] separator in separators)foreach(int count in counts)foreach(int option in options){
   try{string[] parts=text.Split(separator,count,(StringSplitOptions)option);hash=Mix(hash,parts.Length);foreach(string part in parts){hash=Mix(hash,part.Length);foreach(char c in part)hash=Mix(hash,c);}}
   catch(ArgumentOutOfRangeException){hash=Mix(hash,99);}catch(ArgumentException){hash=Mix(hash,98);}
  }
  foreach(string text in texts)foreach(int option in options){try{string[] parts=text.Split(',',(StringSplitOptions)option);hash=Mix(hash,parts.Length);foreach(string part in parts)foreach(char c in part)hash=Mix(hash,c);}catch(ArgumentException){hash=Mix(hash,98);}}
  return hash;
#else
  throw new NotSupportedException("This fixture requires canonical framework references for StringSplitOptions.");
#endif
 }
 public static int Casing(){string[] texts={"","ASCII 123","РЕЛЕ Жж Яя","Σσς ϐϑϕϖ","ß ẞ İ ı ſ K Å","ǅǄǆ Ⱥⱥ","Ꭰꭰ","\U00010400\U00010428\U000104b0\U000104d8\U0001e900\U0001e922","\ud800x\udc00","\0A\uffff"};int hash=17;foreach(string text in texts){string lower=text.ToLowerInvariant(),upper=text.ToUpperInvariant();if(lower!=text.ToLower() || upper!=text.ToUpper())return 1;foreach(char c in lower)hash=Mix(hash,c);foreach(char c in upper)hash=Mix(hash,c);GC.Collect();}string missing=null;try{missing.ToLower();return 2;}catch(NullReferenceException){}return hash;}
 public static int CasingBmp(){int hash=17;for(int block=0;block<256;block++){var chars=new char[256];for(int i=0;i<256;i++)chars[i]=(char)(block*256+i);string text=new string(chars),lower=text.ToLowerInvariant(),upper=text.ToUpperInvariant();for(int i=0;i<256;i++){hash=Mix(hash,lower[i]);hash=Mix(hash,upper[i]);}GC.Collect();}return hash;}
 public static int LastSearches(){int hash=17;string[] texts={"","a","abcaba","ЖaЖ","a\0b\0","\ud83d\ude00x\ud83d\ude00"};string[] patterns={"","a","ba","Ж","\0","longer","\ud83d","\ude00"};foreach(string text in texts){foreach(string pattern in patterns){
#if STRING_ORACLE
 hash=Mix(hash,text.LastIndexOf(pattern,StringComparison.Ordinal));
#else
 hash=Mix(hash,text.LastIndexOf(pattern));
#endif
 }foreach(char c in new[]{'a','Ж','\0','\ud83d'})hash=Mix(hash,text.LastIndexOf(c));}return hash;}
 public static int Splits(){string[] texts={"",",",",,","a,,b,","abc"," Ж \u2000","\0a\0b","\ud83d\ude00x\ud83d\ude00"};char[][] separators={null,new char[0],new[]{','},new[]{'\0'},new[]{' '},new[]{'\ud83d'},new[]{'Ж','x'}};int[] counts={0,1,2,3,int.MaxValue};int hash=17;foreach(string text in texts)foreach(char[] separator in separators)foreach(int count in counts){string[] parts=text.Split(separator,count);hash=Mix(hash,parts.Length);foreach(string part in parts){hash=Mix(hash,part.Length);foreach(char c in part)hash=Mix(hash,c);}}
#if STRING_ORACLE || BINARY_STRING_PROFILE
  if("a,b".Split(',').Length!=2)return 1;
#endif
  string same="no separator";if(!ReferenceEquals(same,same.Split(new[]{','},1)[0]) || !ReferenceEquals(same,same.Split(new[]{','})[0]))return 4;
  try{"x".Split(new[]{','},-1);return 2;}catch(ArgumentOutOfRangeException){}string missing=null;try{missing.Split(new[]{','});return 3;}catch(NullReferenceException){}return hash;
 }
 public static int Trimming(){string spaces="\t\n\v\f\r \u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000";string[] texts={"",spaces,spaces+"text"+spaces," a b ",",,abc,,","\0abc\0","\u200babc\u200b","\ufeffabc\ufeff","\ud83d\ude00x\ud83d\ude00"};char[][] sets={null,new char[0],new[]{','},new[]{'\0'},new[]{' '},new[]{'\ud83d'}};int hash=17;foreach(string text in texts){string[] basic={text.Trim(),text.TrimStart(),text.TrimEnd(),text.Trim(','),text.TrimStart(','),text.TrimEnd(',')};foreach(string value in basic){hash=Mix(hash,value.Length);foreach(char c in value)hash=Mix(hash,c);}foreach(char[] set in sets){string[] parts={text.Trim(set),text.TrimStart(set),text.TrimEnd(set)};foreach(string value in parts){hash=Mix(hash,value.Length);foreach(char c in value)hash=Mix(hash,c);}}}
  string unchanged="text";if(!ReferenceEquals(unchanged,unchanged.Trim()))return 1;object other="text";if(unchanged.CompareTo(other)!=0 || unchanged.CompareTo((object)null)!=1)return 2;try{unchanged.CompareTo(new object());return 3;}catch(ArgumentException){}return hash;
 }
 private struct Packed {public byte Prefix;public char Value;public byte Suffix;}
 private enum Example:byte {One=1}
 public static int ValueBase(){object[] values={null,new object(),"text",new int[1],1,'Ж',true,1.25f,2.5,Example.One,new Packed{Value='x'},(int?)7,(int?)null};for(int i=0;i<values.Length;i++){bool expected=i>=4 && i<=11;if((values[i] is ValueType)!=expected)return 1;if(expected){ValueType value=(ValueType)values[i];if(!ReferenceEquals(value,values[i]))return 2;}}
  if(typeof(ValueType).Name!="ValueType" || typeof(ValueType).FullName!="System.ValueType" || !typeof(ValueType).IsClass || typeof(ValueType).IsValueType)return 3;
  if(!typeof(ValueType).IsAssignableFrom(typeof(int)) || !typeof(ValueType).IsAssignableFrom(typeof(Example)) || !typeof(ValueType).IsAssignableFrom(typeof(Packed)) || !typeof(ValueType).IsAssignableFrom(typeof(Enum)) || typeof(ValueType).IsAssignableFrom(typeof(string)))return 4;
  ValueType[] array={1,Example.One,new Packed{Value='y'}};object[] widened=array;if(!(widened is ValueType[]) || widened[0] is not ValueType)return 5;
  try{ValueType bad=(ValueType)new object();return 6;}catch(InvalidCastException){}return 255;
 }
 public static int Characters(){char[] values={'\0','A','Ж','\ud83d','\ude00','\uffff'};foreach(char c in values){string instance=c.ToString(),direct=char.ToString(c);if(instance.Length!=1 || instance[0]!=c || direct!=instance)return 1;}for(int i=0;i<values.Length;i++){string text=values[i].ToString();if(text[0]!=values[i])return 2;}var packed=new Packed{Prefix=1,Value='Ж',Suffix=2};if(packed.Value.ToString()!="Ж" || packed.Prefix!=1 || packed.Suffix!=2)return 3;return 255;}
 private static int Compare(string left,string right){
#if STRING_ORACLE
 return string.CompareOrdinal(left,right);
#else
 return string.Compare(left,right);
#endif
 }
 public static int Comparisons(){string[] values={null,"","A","a","a\0","a\0b","Ж","\ud83d\ude00","\uffff"};int h=17;foreach(string left in values)foreach(string right in values){int a=Compare(left,right),b=string.CompareOrdinal(left,right);int sa=a==0?0:a<0?-1:1,sb=b==0?0:b<0?-1:1;if(sa!=sb)return 1;
#if !STRING_ORACLE
if(left!=null){int instance=left.CompareTo(right),boxed=left.CompareTo((object)right);if((instance==0?0:instance<0?-1:1)!=sb || (boxed==0?0:boxed<0?-1:1)!=sb)return 2;}
#endif
h=Mix(h,sa);}return h;}
 private static int Mix(int h,int n)=>unchecked(h*31+n);
 private static int Find(string t,string v,int start,int count){
#if STRING_ORACLE
  return t.IndexOf(v,start,count,StringComparison.Ordinal);
#else
  return t.IndexOf(v,start,count);
#endif
 }
 private static bool Prefix(string t,string v){
#if STRING_ORACLE
  return t.StartsWith(v,StringComparison.Ordinal);
#else
  return t.StartsWith(v);
#endif
 }
 private static bool Suffix(string t,string v){
#if STRING_ORACLE
  return t.EndsWith(v,StringComparison.Ordinal);
#else
  return t.EndsWith(v);
#endif
 }
 public static int Searches(){
  string[] texts={"","a","ababa","a\0b\0","\u0416x\u0416","\ud83d\ude00a\ud83d\ude00"};string[] values={"","a","b","aba","\0","\u0416","\ud83d\ude00","missing"};int h=17;
  foreach(string text in texts)foreach(string value in values){
   h=Mix(h,Prefix(text,value)?1:0);h=Mix(h,Suffix(text,value)?1:0);h=Mix(h,text.Contains(value)?1:0);
   for(int start=0;start<=text.Length;start++)for(int count=0;count<=text.Length-start;count++)h=Mix(h,Find(text,value,start,count));
  }
  foreach(string text in texts){
   for(int start=0;start<=text.Length;start++)for(int count=0;count<=text.Length-start;count++){
    h=Mix(h,text.IndexOf('a',start,count));h=Mix(h,text.IndexOfAny(new char[]{'b','\0','\u0416'},start,count));
   }
   h=Mix(h,text.IndexOf('a'));h=Mix(h,text.IndexOf('a',text.Length));h=Mix(h,text.IndexOfAny(new char[0]));h=Mix(h,text.IndexOfAny(new char[]{'a'},0));h=Mix(h,text.Contains('a')?1:0);
#if STRING_ORACLE
   h=Mix(h,text.IndexOf("aba",StringComparison.Ordinal));h=Mix(h,text.IndexOf("aba",text.Length,StringComparison.Ordinal));
#else
   h=Mix(h,text.IndexOf("aba"));h=Mix(h,text.IndexOf("aba",text.Length));
#endif
  }
  GC.Collect();return h;
 }
 private static int Hash(string text){int h=7;for(int i=0;i<text.Length;i++)h=Mix(h,text[i]);return h;}
 public static int Replacements(){
  string[] values={"","a","aaaaa","ababa","a\0b","\u0416x\u0416"};string[] old={"a","aa","aba","\0","\u0416","missing"};string[] replacements={null,"","!","longer","\ud83d\ude00"};int h=0;
  foreach(string text in values){h=Mix(h,Hash(text.Replace('a','\0')));h=Mix(h,Hash(text.Replace('x','x')));
   foreach(string from in old)foreach(string to in replacements)h=Mix(h,Hash(text.Replace(from,to)));
  }GC.Collect();return h;
 }
 public static int Errors(){int checks=0;string t="abc";
  try{t.StartsWith(null);return 1;}catch(ArgumentNullException){checks|=1;}
  try{t.EndsWith(null);return 2;}catch(ArgumentNullException){checks|=2;}
  try{t.IndexOf('a',-1);return 3;}catch(ArgumentOutOfRangeException){checks|=4;}
  try{t.IndexOfAny(null);return 4;}catch(ArgumentNullException){checks|=8;}
  try{t.IndexOf('a',2,2);return 5;}catch(ArgumentOutOfRangeException){checks|=16;}
  try{t.Replace("","a");return 6;}catch(ArgumentException){checks|=32;}
  try{t.Replace(null,"a");return 7;}catch(ArgumentNullException){checks|=64;}
  string nil=null;try{nil.IndexOf('a');return 8;}catch(NullReferenceException){checks|=128;}
  return checks;
 }
}
