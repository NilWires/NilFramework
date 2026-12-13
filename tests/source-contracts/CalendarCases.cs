using System;
namespace SourceContracts;
public static class CalendarCases
{
    private static bool Parse(string text,out DateTime value){
#if SOURCE_CONTRACT_ORACLE
        return DateTime.TryParse(text,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AssumeUniversal|System.Globalization.DateTimeStyles.AdjustToUniversal,out value);
#else
        return DateTime.TryParse(text,out value);
#endif
    }
    public static int Dates()
    {
        int hash=17;
        string[] values={null,"","2026-11-19T12:34:56","2026-11-19T12:34:56Z","2026-11-19 12:34:56Z","2026-11-19T12:34:56.1Z","2026-11-19T12:34:56.1234567Z","2026-11-19T12:34:56+02:30","2026-11-19T12:34:56-14:00","0001-01-01T00:00:00Z","9999-12-31T23:59:59.9999999Z","2000-02-29T01:02:03Z","1900-02-29T00:00:00Z","2026-11-19T24:00:00Z","2026-11-19T12:34:60Z","2026-11-19T12:34:56+14:01","Thu, 19 Nov 2026 12:34:56 GMT","THU, 19 NOV 2026 12:34:56 GMT","thu, 19 nov 2026 12:34:56 gmt","Thu, 19 Nov 2026 12:34:56","Fri, 19 Nov 2026 12:34:56 GMT"," 2026-11-19T12:34:56Z "};
        foreach(string text in values){bool ok=Parse(text,out var value);hash=unchecked(hash*31+(ok?1:0));if(ok){hash=unchecked(hash*31+(int)value.Ticks);hash=unchecked(hash*31+(int)(value.Ticks>>32));if(value.Kind!=DateTimeKind.Utc)return -1;}else if(value.Ticks!=0)return -2;GC.Collect();}
#if !SOURCE_CONTRACT_ORACLE
        if(DateTime.Parse("2026-11-19T12:34:56.1Z").Ticks%TimeSpan.TicksPerSecond!=1000000 || Convert.ToDateTime("2026-11-19T12:34:56Z").Kind!=DateTimeKind.Utc)return -3;
        int errors=0;try{DateTime.Parse(null);}catch(ArgumentNullException){errors++;}try{DateTime.Parse("invalid");}catch(FormatException){errors++;}try{Convert.ToDateTime(null);}catch(ArgumentNullException){errors++;}
        if(errors!=3 || DateTime.TryParse("2026-11-19T12:34:56junk",out _) || DateTime.TryParse("2026-11-19",out _))return -4;
#endif
        return hash;
    }
    private static DateTime Unix(long seconds){
#if SOURCE_CONTRACT_ORACLE
        if(seconds<0 || seconds>253402300799L)throw new ArgumentOutOfRangeException();return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
#else
        return DateTime.FromUnixTimeSeconds(seconds);
#endif
    }
    private static long UnixSeconds(DateTime value){
#if SOURCE_CONTRACT_ORACLE
        return new DateTimeOffset(DateTime.SpecifyKind(value,DateTimeKind.Utc)).ToUnixTimeSeconds();
#else
        return value.ToUnixTimeSeconds();
#endif
    }
    public static int TimeValues()
    {
        int hash=17;
        foreach(long seconds in new[]{0L,1L,2147483647L,4294967295L,253402300799L,-1L,253402300800L}){
            try{var date=Unix(seconds);if(UnixSeconds(date)!=seconds || date.Kind!=DateTimeKind.Utc)return -1;hash=unchecked(hash*31+(int)date.Ticks);}catch(ArgumentOutOfRangeException){hash=unchecked(hash*31+99);}
        }
        foreach(long ticks in new[]{0L,621355967999999999L,621355968000000000L,621355968000000001L,3155378975999999999L})hash=unchecked(hash*31+(int)UnixSeconds(new DateTime(ticks,DateTimeKind.Utc)));
        foreach(long value in new[]{0L,1L,-1L,123456L,922337203685L,-922337203685L,long.MaxValue,long.MinValue})for(int unit=0;unit<5;unit++){
            try{TimeSpan span=unit==0?TimeSpan.FromMilliseconds(value):unit==1?TimeSpan.FromSeconds(value):unit==2?TimeSpan.FromMinutes(value):unit==3?TimeSpan.FromHours(value):TimeSpan.FromDays(value);hash=unchecked(hash*31+(int)span.Ticks);hash=unchecked(hash*31+(int)(span.Ticks>>32));}
            catch(OverflowException){hash=unchecked(hash*31+98);}
            catch(ArgumentOutOfRangeException){hash=unchecked(hash*31+98);}
        }
        var now=new DateTime(123456);if(now.CompareTo((object)null)!=1 || now.CompareTo((object)new DateTime(123456))!=0)return -2;
        var duration=new TimeSpan(7);if(duration.CompareTo((object)null)!=1 || duration.CompareTo((object)new TimeSpan(8))>=0)return -3;
        int errors=0;try{now.CompareTo((object)1);}catch(ArgumentException){errors++;}try{duration.CompareTo((object)1);}catch(ArgumentException){errors++;}if(errors!=2)return -4;
        return hash;
    }
}
