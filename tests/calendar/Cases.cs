using System;
namespace CalendarTests;
public static class Cases
{
    public static int DurationFormatting(){long[] ticks={0,1,-1,10000,-10000,10000000,864000000000,900610000001,-900610000001,long.MinValue,long.MaxValue};string[] expected={"00:00:00","00:00:00.0000001","-00:00:00.0000001","00:00:00.0010000","-00:00:00.0010000","00:00:01","1.00:00:00","1.01:01:01.0000001","-1.01:01:01.0000001","-10675199.02:48:05.4775808","10675199.02:48:05.4775807"};for(int i=0;i<ticks.Length;i++){var value=new TimeSpan(ticks[i]);object boxed=value;GC.Collect();if(value.ToString()!=expected[i] || boxed.ToString()!=expected[i])return i+1;}return 255;}
    public static int Dates()
    {
        int bits=0;var value=new DateTime(2024,2,29,23,59,58,123,DateTimeKind.Utc);
        if(value.Year==2024 && value.Month==2 && value.Day==29 && value.DayOfYear==60)bits|=1;
        if(value.Hour==23 && value.Minute==59 && value.Second==58 && value.Millisecond==123)bits|=2;
        if(value.DayOfWeek==DayOfWeek.Thursday && value.Kind==DateTimeKind.Utc && value.Date==new DateTime(2024,2,29))bits|=4;
        if(value.TimeOfDay==new TimeSpan(0,23,59,58,123))bits|=8;
        if(value.AddYears(1).Day==28 && value.AddMonths(12).Month==2 && value.AddMonths(-12).Year==2023)bits|=16;
        if(new DateTime(2000,1,31).AddMonths(1)==new DateTime(2000,2,29) && new DateTime(1900,1,31).AddMonths(1)==new DateTime(1900,2,28))bits|=32;
        if(DateTime.SpecifyKind(value,DateTimeKind.Local)==value && DateTime.SpecifyKind(value,DateTimeKind.Local).Ticks==value.Ticks)bits|=64;
        if(DateTime.MinValue.Year==1 && DateTime.MaxValue.Year==9999 && DateTime.MaxValue.Month==12 && DateTime.MaxValue.Day==31)bits|=128;
        return bits;
    }
    public static int Durations()
    {
        int bits=0;var span=new TimeSpan(-2,-3,-4,-5,-6);
        if(span.Days==-2 && span.Hours==-3 && span.Minutes==-4 && span.Seconds==-5 && span.Milliseconds==-6)bits|=1;
        if(span.Duration()==-span && span+span.Negate()==TimeSpan.Zero)bits|=2;
        if(TimeSpan.FromDays(1.5).Ticks==1296000000000 && TimeSpan.FromSeconds(1.25).Ticks==12500000)bits|=4;
        if(TimeSpan.FromMilliseconds(1.23456).Ticks==12345 && TimeSpan.FromTicks(1).Ticks==1)bits|=8;
        if(TimeSpan.FromMinutes(1).TotalSeconds==60 && TimeSpan.FromHours(1).TotalMinutes==60)bits|=16;
        if(new TimeSpan(1,2,3).Ticks==37230000000 && new TimeSpan(1,2,3,4).Ticks==937840000000)bits|=32;
        if(TimeSpan.Compare(span,TimeSpan.Zero)<0 && span.Equals((object)span) && span.GetHashCode()==new TimeSpan(span.Ticks).GetHashCode())bits|=64;
        if(TimeSpan.MaxValue>TimeSpan.Zero && TimeSpan.MinValue<TimeSpan.Zero && span.Duration().CompareTo(span)>0)bits|=128;
        return bits;
    }
    public static int Errors()
    {
        int bits=0;
        try{_=new DateTime(1900,2,29);}catch(ArgumentOutOfRangeException e){if(e.ParamName==null)bits|=1;}
        try{_=DateTime.MinValue.AddTicks(-1);}catch(ArgumentOutOfRangeException e){if(e.ParamName=="value")bits|=2;}
        try{_=DateTime.MaxValue.AddTicks(1);}catch(ArgumentOutOfRangeException e){if(e.ParamName=="value")bits|=4;}
        try{_=new DateTime(1,(DateTimeKind)3);}catch(ArgumentException e){if(e.ParamName=="kind")bits|=8;}
        try{_=TimeSpan.MaxValue+new TimeSpan(1);}catch(OverflowException){bits|=16;}
        try{_=TimeSpan.MinValue.Negate();}catch(OverflowException){bits|=32;}
        try{_=TimeSpan.FromSeconds(double.NaN);}catch(ArgumentException e){if(e.ParamName==null)bits|=64;}
        try{_=TimeSpan.FromSeconds(double.PositiveInfinity);}catch(OverflowException){bits|=128;}
        return bits;
    }
    private static int Mix(int hash,long value)=>unchecked(hash*31+(int)value+(int)(value>>32));
    public static int MatrixGregorian()
    {
        int hash=17;
        for(int year=1;year<=9999;year+=97)for(int month=1;month<=12;month++){
            int last=DateTime.DaysInMonth(year,month);var date=new DateTime(year,month,last,12,34,56,789,DateTimeKind.Utc);
            hash=Mix(hash,date.Ticks);hash=Mix(hash,date.Year*10000+date.Month*100+date.Day);
            hash=Mix(hash,date.DayOfYear*10+(int)date.DayOfWeek);hash=Mix(hash,date.AddMonths(-month+1).Ticks);
            if(year<9999)hash=Mix(hash,date.AddYears(1).Ticks);
        }
        return hash;
    }
    public static int MatrixArithmetic()
    {
        var date=new DateTime(2000,2,29,12,13,14,123,DateTimeKind.Utc);int hash=17;
        foreach(double value in new[]{-123.1234567,-1.5,-0.000001,0,0.000001,1.1,123.1234567}){
            hash=Mix(hash,date.AddDays(value).Ticks);hash=Mix(hash,date.AddSeconds(value).Ticks);
            hash=Mix(hash,date.AddMilliseconds(value).Ticks);hash=Mix(hash,TimeSpan.FromSeconds(value).Ticks);
        }
        for(int months=-25;months<=25;months++)hash=Mix(hash,date.AddMonths(months).Ticks);
        return hash;
    }
    public static int CalendarLimits()
    {
        int bits=0;
        try{_=DateTime.MaxValue.AddYears(1);}catch(ArgumentOutOfRangeException e){if(e.ParamName=="value")bits|=1;}
        try{_=DateTime.MinValue.AddYears(-1);}catch(ArgumentOutOfRangeException e){if(e.ParamName=="value")bits|=2;}
        try{_=new DateTime(0,1,1,0,0,0,(DateTimeKind)3);}catch(ArgumentException e){if(e.ParamName=="kind")bits|=4;}
        try{_=new TimeSpan(int.MaxValue,0,0,0,int.MaxValue);}catch(ArgumentOutOfRangeException e){if(e.ParamName==null)bits|=8;}
        if(TimeSpan.MaxValue.TotalMilliseconds==922337203685477.0 && TimeSpan.MinValue.TotalMilliseconds== -922337203685477.0)bits|=16;
        if(new DateTime(1,DateTimeKind.Local).Ticks==1 && DateTime.SpecifyKind(DateTime.MaxValue,DateTimeKind.Local).Ticks==DateTime.MaxValue.Ticks)bits|=32;
        if(new DateTime(2000,1,1).AddDays(double.NaN)==new DateTime(2000,1,1))bits|=64;
        if(new DateTime(2000,1,1).Add(TimeSpan.FromTicks(7)).Subtract(TimeSpan.FromTicks(7))==new DateTime(2000,1,1))bits|=128;
        return bits;
    }
}
