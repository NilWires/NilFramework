using System;
namespace System;

public enum DateTimeKind {Unspecified=0,Utc=1,Local=2}
public enum DayOfWeek {Sunday=0,Monday=1,Tuesday=2,Wednesday=3,Thursday=4,Friday=5,Saturday=6}

public readonly partial struct TimeSpan
{
    public const long TicksPerMillisecond=10000,TicksPerSecond=10000000,TicksPerMinute=600000000,TicksPerHour=36000000000,TicksPerDay=864000000000;
    public TimeSpan(int hours,int minutes,int seconds):this(0,hours,minutes,seconds,0){}
    public TimeSpan(int days,int hours,int minutes,int seconds):this(days,hours,minutes,seconds,0){}
    public TimeSpan(int days,int hours,int minutes,int seconds,int milliseconds)
    {
        long total=((((long)days*24+hours)*60+minutes)*60+seconds)*1000+milliseconds;
        if(total>long.MaxValue/TicksPerMillisecond || total<long.MinValue/TicksPerMillisecond)throw new ArgumentOutOfRangeException(null,"TimeSpan is too long.");
        ticks=total*TicksPerMillisecond;
    }
    public static TimeSpan MinValue=>new TimeSpan(long.MinValue);
    public static TimeSpan MaxValue=>new TimeSpan(long.MaxValue);
    public int Days=>(int)(ticks/TicksPerDay);
    public int Hours=>(int)(ticks/TicksPerHour%24);
    public int Minutes=>(int)(ticks/TicksPerMinute%60);
    public int Seconds=>(int)(ticks/TicksPerSecond%60);
    public int Milliseconds=>(int)(ticks/TicksPerMillisecond%1000);
    public double TotalDays=>(double)ticks/TicksPerDay;
    public double TotalHours=>(double)ticks/TicksPerHour;
    public double TotalMinutes=>(double)ticks/TicksPerMinute;
    public double TotalSeconds=>(double)ticks/TicksPerSecond;
    public static TimeSpan FromDays(double value)=>Interval(value,TicksPerDay);
    public static TimeSpan FromHours(double value)=>Interval(value,TicksPerHour);
    public static TimeSpan FromMinutes(double value)=>Interval(value,TicksPerMinute);
    public static TimeSpan FromSeconds(double value)=>Interval(value,TicksPerSecond);
    private static TimeSpan Interval(double value,long scale)
    {
        if(double.IsNaN(value))throw new ArgumentException("TimeSpan does not accept NaN.");
        double result=value*scale;
        if(result>long.MaxValue || result<long.MinValue || double.IsInfinity(result))throw new OverflowException("TimeSpan is too long.");
        if(result==long.MaxValue)return MaxValue;
        return new TimeSpan((long)result);
    }
    public TimeSpan Add(TimeSpan value)=>new TimeSpan(checked(ticks+value.ticks));
    public TimeSpan Subtract(TimeSpan value)=>new TimeSpan(checked(ticks-value.ticks));
    public TimeSpan Negate(){if(ticks==long.MinValue)throw new OverflowException();return new TimeSpan(-ticks);}
    public TimeSpan Duration()=>ticks<0?Negate():this;
    public static int Compare(TimeSpan left,TimeSpan right)=>left.ticks<right.ticks?-1:left.ticks>right.ticks?1:0;
    public int CompareTo(TimeSpan value)=>Compare(this,value);
    public bool Equals(TimeSpan value)=>ticks==value.ticks;
    public static bool Equals(TimeSpan left,TimeSpan right)=>left.ticks==right.ticks;
    public override bool Equals(object? value)=>value is TimeSpan other && Equals(other);
    public override int GetHashCode()=>unchecked((int)ticks^(int)(ticks>>32));
    // Invariant constant duration format; unsigned magnitude preserves MinValue.
    public override string ToString(){ulong value=ticks<0?(ulong)(-(ticks+1))+1:(ulong)ticks;int days=(int)(value/(ulong)TicksPerDay),fraction=(int)(value%(ulong)TicksPerSecond),digits=0;for(int n=days;n>0;n/=10)digits++;var text=new char[(ticks<0?1:0)+(days!=0?digits+1:0)+8+(fraction!=0?8:0)];int at=0;if(ticks<0)text[at++]='-';if(days!=0){SpanDigits(text,at,days,digits);at+=digits;text[at++]='.';}SpanDigits(text,at,(int)(value/(ulong)TicksPerHour%24),2);at+=2;text[at++]=':';SpanDigits(text,at,(int)(value/(ulong)TicksPerMinute%60),2);at+=2;text[at++]=':';SpanDigits(text,at,(int)(value/(ulong)TicksPerSecond%60),2);at+=2;if(fraction!=0){text[at++]='.';SpanDigits(text,at,fraction,7);}return new string(text);}
    private static void SpanDigits(char[] text,int at,int value,int count){for(int i=count-1;i>=0;i--){text[at+i]=(char)('0'+value%10);value/=10;}}
    public static TimeSpan operator +(TimeSpan left,TimeSpan right)=>left.Add(right);
    public static TimeSpan operator -(TimeSpan left,TimeSpan right)=>left.Subtract(right);
    public static TimeSpan operator -(TimeSpan value)=>value.Negate();
    public static TimeSpan operator +(TimeSpan value)=>value;
    public static bool operator ==(TimeSpan left,TimeSpan right)=>left.ticks==right.ticks;
    public static bool operator !=(TimeSpan left,TimeSpan right)=>left.ticks!=right.ticks;
    public static bool operator <(TimeSpan left,TimeSpan right)=>left.ticks<right.ticks;
    public static bool operator >(TimeSpan left,TimeSpan right)=>left.ticks>right.ticks;
    public static bool operator <=(TimeSpan left,TimeSpan right)=>left.ticks<=right.ticks;
    public static bool operator >=(TimeSpan left,TimeSpan right)=>left.ticks>=right.ticks;
}

public readonly partial struct DateTime
{
    public override string ToString()=>FormatGeneral();
    private string FormatGeneral()
    {
        // Invariant G is fixed width. Parameterless/boxed formatting must not
        // retain the custom-format parser and its globalization dependencies.
        var text=new char[19];Parts(out int year,out int month,out int day,out _);
        Digits(text,0,month,2);text[2]='/';Digits(text,3,day,2);text[5]='/';Digits(text,6,year,4);
        text[10]=' ';Digits(text,11,Hour,2);text[13]=':';Digits(text,14,Minute,2);text[16]=':';Digits(text,17,Second,2);
        return new string(text);
    }
    // Keep the fixed-width wire-format fast path; other invariant formats use
    // the pinned managed nanoFramework formatter, with no timezone database.
    public string ToString(string? format)
    {
        if(string.IsNullOrEmpty(format) || format=="G")return FormatGeneral();
        if(format!="u" && format!="s")return System.Globalization.DateTimeFormat.Format(this,format!,System.Globalization.DateTimeFormatInfo.CurrentInfo);
        char[] text=new char[format=="u"?20:19];
        Parts(out int year,out int month,out int day,out _);
        Digits(text,0,year,4);text[4]='-';Digits(text,5,month,2);text[7]='-';Digits(text,8,day,2);
        text[10]=format=="u"?' ':'T';Digits(text,11,Hour,2);text[13]=':';Digits(text,14,Minute,2);text[16]=':';Digits(text,17,Second,2);
        if(format=="u")text[19]='Z';
        // Like desktop DateTime.ToString("u"), this formats fields; it does not
        // convert Local/Unspecified ticks to UTC.
        return new string(text);
    }
    private static void Digits(char[] text,int start,int value,int count){for(int i=count-1;i>=0;i--){text[start+i]=(char)('0'+value%10);value/=10;}}
    private const long MaximumTicks=3155378975999999999L;
    public DateTime(long ticks,DateTimeKind kind)
    {
        if(ticks<0 || ticks>MaximumTicks)throw new ArgumentOutOfRangeException("ticks");
        if((uint)kind>2)throw new ArgumentException("Invalid DateTimeKind.","kind");
        this.ticks=ticks|((long)kind<<62);
    }
    public DateTime(int year,int month,int day):this(DateTicks(year,month,day)){}
    public DateTime(int year,int month,int day,int hour,int minute,int second):this(year,month,day,hour,minute,second,0,DateTimeKind.Unspecified){}
    public DateTime(int year,int month,int day,int hour,int minute,int second,DateTimeKind kind):this(year,month,day,hour,minute,second,0,kind){}
    public DateTime(int year,int month,int day,int hour,int minute,int second,int millisecond):this(year,month,day,hour,minute,second,millisecond,DateTimeKind.Unspecified){}
    public DateTime(int year,int month,int day,int hour,int minute,int second,int millisecond,DateTimeKind kind):this(Combine(year,month,day,hour,minute,second,millisecond,kind),kind){}
    private static long Combine(int year,int month,int day,int hour,int minute,int second,int millisecond,DateTimeKind kind)
    {
        if((uint)kind>2)throw new ArgumentException("Invalid DateTimeKind.","kind");long date=DateTicks(year,month,day);
        if((uint)hour>23 || (uint)minute>59 || (uint)second>59)throw new ArgumentOutOfRangeException(null,"Invalid time.");
        if((uint)millisecond>999)throw new ArgumentOutOfRangeException("millisecond");
        return date+((hour*60L+minute)*60+second)*TimeSpan.TicksPerSecond+millisecond*TimeSpan.TicksPerMillisecond;
    }
    public static DateTime MaxValue=>new DateTime(MaximumTicks);
    public DateTimeKind Kind=>(DateTimeKind)((ulong)ticks>>62);
    public static DateTime SpecifyKind(DateTime value,DateTimeKind kind)=>new DateTime(value.Ticks,kind);
    public DateTime Date=>new DateTime(Ticks-Ticks%TimeSpan.TicksPerDay,Kind);
    public TimeSpan TimeOfDay=>new TimeSpan(Ticks%TimeSpan.TicksPerDay);
    public int Hour=>(int)(Ticks/TimeSpan.TicksPerHour%24);
    public int Minute=>(int)(Ticks/TimeSpan.TicksPerMinute%60);
    public int Second=>(int)(Ticks/TimeSpan.TicksPerSecond%60);
    public int Millisecond=>(int)(Ticks/TimeSpan.TicksPerMillisecond%1000);
    public DayOfWeek DayOfWeek=>(DayOfWeek)((Ticks/TimeSpan.TicksPerDay+1)%7);
    public static bool IsLeapYear(int year){if(year<1 || year>9999)throw new ArgumentOutOfRangeException("year");return year%4==0 && (year%100!=0 || year%400==0);}
    private static int MonthDays(int year,int month)=>month==2?(IsLeapYear(year)?29:28):month==4 || month==6 || month==9 || month==11?30:31;
    public static int DaysInMonth(int year,int month){if(month<1 || month>12)throw new ArgumentOutOfRangeException("month");if(year<1 || year>9999)throw new ArgumentOutOfRangeException("year");return MonthDays(year,month);}
    private static long DateTicks(int year,int month,int day)
    {
        if(year<1 || year>9999 || month<1 || month>12 || day<1 || day>MonthDays(year,month))throw new ArgumentOutOfRangeException(null,"Invalid date.");
        int y=year-1,days=y*365+y/4-y/100+y/400+day-1;
        for(int m=1;m<month;m++)days+=MonthDays(year,m);
        return days*TimeSpan.TicksPerDay;
    }
    // Decompose Gregorian cycles. All intermediates fit 32 bits (year 1..9999).
    private void Parts(out int year,out int month,out int day,out int dayOfYear)
    {
        int n=(int)(Ticks/TimeSpan.TicksPerDay),y400=n/146097;n-=y400*146097;
        int y100=n/36524;if(y100==4)y100=3;n-=y100*36524;
        int y4=n/1461;n-=y4*1461;int y1=n/365;if(y1==4)y1=3;n-=y1*365;
        year=y400*400+y100*100+y4*4+y1+1;dayOfYear=n+1;month=1;
        while(n>=MonthDays(year,month)){n-=MonthDays(year,month);month++;}day=n+1;
    }
    public int Year{get{Parts(out int year,out _,out _,out _);return year;}}
    public int Month{get{Parts(out _,out int month,out _,out _);return month;}}
    public int Day{get{Parts(out _,out _,out int day,out _);return day;}}
    public int DayOfYear{get{Parts(out _,out _,out _,out int day);return day;}}
    public DateTime AddTicks(long value){long current=Ticks;if(value< -current || value>MaximumTicks-current)throw new ArgumentOutOfRangeException("value");return new DateTime(current+value,Kind);}
    public DateTime Add(TimeSpan value)=>AddTicks(value.Ticks);
    public DateTime Subtract(TimeSpan value){if(value.Ticks==long.MinValue)throw new ArgumentOutOfRangeException("value");return AddTicks(-value.Ticks);}
    public TimeSpan Subtract(DateTime value)=>new TimeSpan(Ticks-value.Ticks);
    private DateTime AddInterval(double value,long scale)
    {
        if(double.IsNaN(value))return this;
        if(double.IsInfinity(value) || value>MaximumTicks/(double)scale || value< -MaximumTicks/(double)scale)throw new ArgumentOutOfRangeException("value");
        // Match modern .NET: integral and fractional parts are converted separately.
        long integral=(long)value;long delta=checked(integral*scale+(long)((value-integral)*scale));return AddTicks(delta);
    }
    public DateTime AddDays(double value)=>AddInterval(value,TimeSpan.TicksPerDay);
    public DateTime AddHours(double value)=>AddInterval(value,TimeSpan.TicksPerHour);
    public DateTime AddMinutes(double value)=>AddInterval(value,TimeSpan.TicksPerMinute);
    public DateTime AddSeconds(double value)=>AddInterval(value,TimeSpan.TicksPerSecond);
    public DateTime AddMilliseconds(double value)=>AddInterval(value,TimeSpan.TicksPerMillisecond);
    public DateTime AddMonths(int months)
    {
        if(months< -120000 || months>120000)throw new ArgumentOutOfRangeException("months");
        Parts(out int year,out int month,out int day,out _);int total=(year-1)*12+month-1+months;
        if(total<0 || total>=9999*12)throw new ArgumentOutOfRangeException("months");
        year=total/12+1;month=total%12+1;int last=MonthDays(year,month);if(day>last)day=last;
        return new DateTime(DateTicks(year,month,day)+Ticks%TimeSpan.TicksPerDay,Kind);
    }
    public DateTime AddYears(int years){if(years< -10000 || years>10000)throw new ArgumentOutOfRangeException("years");if(Year+years<1 || Year+years>9999)throw new ArgumentOutOfRangeException("value");return AddMonths(years*12);}
    public static int Compare(DateTime left,DateTime right)=>left.Ticks<right.Ticks?-1:left.Ticks>right.Ticks?1:0;
    public int CompareTo(DateTime value)=>Compare(this,value);
    public bool Equals(DateTime value)=>Ticks==value.Ticks;
    public static bool Equals(DateTime left,DateTime right)=>left.Ticks==right.Ticks;
    public override bool Equals(object? value)=>value is DateTime other && Equals(other);
    public override int GetHashCode()=>unchecked((int)Ticks^(int)(Ticks>>32));
    public static DateTime operator +(DateTime date,TimeSpan span)=>date.Add(span);
    public static DateTime operator -(DateTime date,TimeSpan span)=>date.Subtract(span);
    public static TimeSpan operator -(DateTime left,DateTime right)=>left.Subtract(right);
    public static bool operator ==(DateTime left,DateTime right)=>left.Ticks==right.Ticks;
    public static bool operator !=(DateTime left,DateTime right)=>left.Ticks!=right.Ticks;
    public static bool operator <(DateTime left,DateTime right)=>left.Ticks<right.Ticks;
    public static bool operator >(DateTime left,DateTime right)=>left.Ticks>right.Ticks;
    public static bool operator <=(DateTime left,DateTime right)=>left.Ticks<=right.Ticks;
    public static bool operator >=(DateTime left,DateTime right)=>left.Ticks>=right.Ticks;
}
