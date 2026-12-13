using System;
namespace System;

public readonly partial struct DateTime
{
    public static DateTime UnixEpoch=>new DateTime(621355968000000000L,DateTimeKind.Utc);
    public static DateTime Today=>UtcNow.Date;
    public static DateTime FromUnixTimeSeconds(long seconds)
    {
        // nanoFramework's factory accepts non-negative Unix timestamps only.
        if(seconds<0 || seconds>253402300799L)throw new ArgumentOutOfRangeException(nameof(seconds));
        return new DateTime(621355968000000000L+seconds*TimeSpan.TicksPerSecond,DateTimeKind.Utc);
    }
    public long ToUnixTimeSeconds()=>Ticks/TimeSpan.TicksPerSecond-62135596800L;
    public int CompareTo(object? value)=>value==null?1:value is DateTime other?CompareTo(other):throw new ArgumentException("Object must be a DateTime.",nameof(value));
    public static DateTime Parse(string s)
    {
        if(s==null)throw new ArgumentNullException(nameof(s));
        if(!TryParse(s,out var value))throw new FormatException("Invalid invariant UTC date.");
        return value;
    }
    public static bool TryParse(string? s,out DateTime result)
    {
        result=MinValue;if(s==null)return false;s=s.Trim();if(s.Length==0)return false;
        int at=0,year,month,day,hour,minute,second,weekday=-1;
        bool rfc=s.Length>3 && s[3]==',';
        if(rfc){
            weekday=Word(s,0,"SunMonTueWedThuFriSat");if(weekday<0)return false;at=4;
            if(!Take(s,ref at,' ') || !Number(s,ref at,1,2,out day) || !Take(s,ref at,' '))return false;
            month=Word(s,at,"JanFebMarAprMayJunJulAugSepOctNovDec")+1;at+=3;
            if(month==0 || !Take(s,ref at,' ') || !Number(s,ref at,4,4,out year) || !Take(s,ref at,' '))return false;
        }else{
            if(!Number(s,ref at,4,4,out year) || !Take(s,ref at,'-') || !Number(s,ref at,2,2,out month) || !Take(s,ref at,'-') || !Number(s,ref at,2,2,out day))return false;
            if(at>=s.Length || (s[at]!='T' && s[at]!=' '))return false;at++;
        }
        if(!Number(s,ref at,2,2,out hour) || !Take(s,ref at,':') || !Number(s,ref at,2,2,out minute) || !Take(s,ref at,':') || !Number(s,ref at,2,2,out second))return false;
        if(year<1 || year>9999 || month<1 || month>12 || day<1 || day>DaysInMonth(year,month) || hour>23 || minute>59 || second>59)return false;
        long fraction=0;
        if(!rfc && at<s.Length && s[at]=='.'){
            at++;int digits=0;while(at<s.Length && s[at]>='0' && s[at]<='9' && digits<7){fraction=fraction*10+s[at++]-'0';digits++;}
            if(digits==0)return false;while(digits++<7)fraction*=10;
        }
        long offset=0;
        if(rfc){
            if(at<s.Length){if(!Take(s,ref at,' ') || at+3!=s.Length || !AsciiEqual(s[at],'G') || !AsciiEqual(s[at+1],'M') || !AsciiEqual(s[at+2],'T'))return false;at+=3;}
        }else if(at<s.Length){
            char suffix=s[at++];
            if(suffix=='Z' || suffix=='z'){}
            else if(suffix=='+' || suffix=='-'){
                if(!Number(s,ref at,2,2,out int hours) || !Take(s,ref at,':') || !Number(s,ref at,2,2,out int minutes) || hours>14 || minutes>59 || hours==14&&minutes!=0)return false;
                offset=((long)hours*60+minutes)*TimeSpan.TicksPerMinute;if(suffix=='-')offset=-offset;
            }else return false;
        }
        if(at!=s.Length)return false;
        var date=new DateTime(year,month,day,hour,minute,second,DateTimeKind.Utc);
        if(weekday>=0 && (int)date.DayOfWeek!=weekday)return false;
        long value=date.Ticks+fraction-offset;if(value<0 || value>MaximumTicks)return false;
        result=new DateTime(value,DateTimeKind.Utc);return true;
    }
    private static bool Take(string s,ref int at,char value){if(at>=s.Length || s[at]!=value)return false;at++;return true;}
    private static bool Number(string s,ref int at,int minimum,int maximum,out int value){int start=at;value=0;while(at<s.Length && at-start<maximum && s[at]>='0' && s[at]<='9')value=value*10+s[at++]-'0';return at-start>=minimum;}
    private static bool AsciiEqual(char left,char right){if(left>='a'&&left<='z')left=(char)(left-32);if(right>='a'&&right<='z')right=(char)(right-32);return left==right;}
    private static int Word(string s,int at,string words){if(at<0 || at>s.Length-3)return -1;for(int i=0;i<words.Length;i+=3)if(AsciiEqual(s[at],words[i]) && AsciiEqual(s[at+1],words[i+1]) && AsciiEqual(s[at+2],words[i+2]))return i/3;return -1;}
}

public readonly partial struct TimeSpan
{
    public static TimeSpan FromMilliseconds(long value)=>new TimeSpan(checked(value*TicksPerMillisecond));
    public static TimeSpan FromSeconds(long value)=>new TimeSpan(checked(value*TicksPerSecond));
    public static TimeSpan FromMinutes(long value)=>new TimeSpan(checked(value*TicksPerMinute));
    public static TimeSpan FromHours(long value)=>new TimeSpan(checked(value*TicksPerHour));
    public static TimeSpan FromDays(long value)=>new TimeSpan(checked(value*TicksPerDay));
    public int CompareTo(object? value)=>value==null?1:value is TimeSpan other?CompareTo(other):throw new ArgumentException("Object must be a TimeSpan.",nameof(value));
}
