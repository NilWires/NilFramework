using System;
namespace EnumMetadata;
public static class Cases
{
    private enum Code:byte {None=0,A=1,Alias=1,High=200}
    private enum Signed:sbyte {Zero=0,Positive=7,Negative=-1,Minimum=-128}
    [Flags]private enum Flags:ushort {None=0,Read=1,Write=2,All=3}
    private enum Long:long {Minimum=long.MinValue,Maximum=long.MaxValue}
    private enum Wide:ulong {Zero=0,Maximum=ulong.MaxValue}
    private enum Empty{}
    private enum Unicode {Å=1}
    private enum Short:short {Minimum=short.MinValue,Maximum=short.MaxValue}
    private enum Unsigned:uint {Maximum=uint.MaxValue}
    private enum Integer:int {Minimum=int.MinValue,Maximum=int.MaxValue}
    private interface IMutate {void Set(sbyte value);}
    private struct Narrow:IMutate {public sbyte Value;public void Set(sbyte value)=>Write(ref Value,value);}
    private sealed class Holder {public short Value=-1;}
    private static sbyte staticValue=-1;
    private static void Write(ref sbyte value,sbyte next){value=next;}
    private static void Write(ref short value,short next){value=next;}
    private static void Write(ref byte value,byte next){value=next;}
    private static Narrow Copy(Narrow value)=>value;
    public static int ProfileLimits()
    {
        bool parsed=Enum.TryParse("å",true,out Unicode output);
        return parsed && output==Unicode.Å && !Enum.TryParse<Code>("ſ",true,out _) && Enum.Parse<Unicode>("Å")==Unicode.Å && Enum.Parse<Unicode>("1",true)==Unicode.Å && Enum.Parse<Code>("high",true)==Code.High?255:0;
    }
    public static int Boundaries()
    {
        int checks=0;if((short)Enum.Parse<Short>("-32768")==short.MinValue && (short)Enum.Parse<Short>("32767")==short.MaxValue)checks|=1;
        if(!Enum.TryParse<Short>("32768",out _) && !Enum.TryParse<Short>("-32769",out _))checks|=2;
        if(Enum.Parse<Unsigned>("4294967295")==Unsigned.Maximum && !Enum.TryParse<Unsigned>("4294967296",out _))checks|=4;
        if(Enum.Parse<Integer>("-2147483648")==Integer.Minimum && Enum.Parse<Integer>("2147483647")==Integer.Maximum && !Enum.TryParse<Integer>("2147483648",out _))checks|=8;
        if((ushort)Enum.Parse<Flags>("65535")==ushort.MaxValue && !Enum.TryParse<Flags>("65536",out _))checks|=16;
        Signed output=Signed.Negative;if(!Enum.TryParse("missing",out output) && output==0)checks|=32;
        if((int)Enum.Parse<Empty>("10")==10 && !Enum.IsDefined(Enum.Parse<Empty>("10")))checks|=64;
        if((byte)Enum.Parse<Code>("255")==255 && !Enum.TryParse<Code>("256",out _) && !Enum.TryParse<Wide>("1\0 ",out _))checks|=128;
        return checks;
    }
    public static int SmallStorage()
    {
        int checks=0;sbyte small=1;Write(ref small,-120);if(small==-120)checks|=1;Write(ref small,7);if(small==7)checks|=2;
        short word=-1;Write(ref word,1234);if(word==1234)checks|=4;
        var holder=new Holder();Write(ref holder.Value,321);if(holder.Value==321)checks|=8;
        Write(ref staticValue,9);if(staticValue==9)checks|=16;
        var record=new Narrow{Value=-1};Write(ref record.Value,5);var copy=Copy(record);if(copy.Value==5 && copy.Equals(new Narrow{Value=5}))checks|=32;
        object boxed=new Narrow{Value=-1};((IMutate)boxed).Set(7);object other=new Narrow{Value=7};if(object.Equals(boxed,other) && boxed.GetHashCode()==other.GetHashCode())checks|=64;
        var bytes=new byte[]{11,22,33};Write(ref bytes[1],250);if(bytes[0]==11 && bytes[1]==250 && bytes[2]==33)checks|=128;
        return checks;
    }
    public static int Names()
    {
        int checks=0;string[] names=Enum.GetNames<Code>();if(names.Length==4 && names[0]=="None" && names[3]=="High")checks|=1;
        var values=Enum.GetValues<Code>();if(values.Length==4 && values[0]==Code.None && values[1]==Code.A && values[2]==Code.Alias && values[3]==Code.High)checks|=2;
        object[] boxed=new object[values.Length];Array.Copy(values,boxed,values.Length);if((object)values is Code[] && boxed[0] is Code && boxed[0] is not byte)checks|=4;
        names[0]="changed";values[0]=Code.High;if(Enum.GetNames<Code>()[0]=="None" && Enum.GetValues<Code>()[0]==Code.None)checks|=8;
        string? alias=Enum.GetName(Code.A);if((alias=="A" || alias=="Alias") && Enum.GetName((Code)9)==null)checks|=16;
        if(Enum.IsDefined(Code.High) && !Enum.IsDefined((Code)9) && Enum.IsDefined(Flags.All))checks|=32;
        var signed=Enum.GetValues<Signed>();if(signed[0]==Signed.Zero && signed[1]==Signed.Positive && signed[2]==Signed.Minimum && signed[3]==Signed.Negative)checks|=64;
        if(Enum.GetValues<Empty>().Length==0 && Enum.GetNames<Empty>().Length==0 && !Enum.IsDefined((Empty)0))checks|=128;
        return checks;
    }
    public static int Numbers()
    {
        int checks=0;if(Enum.Parse<Code>(" 200 ")==Code.High)checks|=1;
        if(Enum.Parse<Signed>("-128")==Signed.Minimum && Enum.Parse<Signed>("+7")==Signed.Positive)checks|=2;
        if(Enum.Parse<Long>("-9223372036854775808")==Long.Minimum && Enum.Parse<Long>("9223372036854775807")==Long.Maximum)checks|=4;
        if(Enum.Parse<Wide>("18446744073709551615")==Wide.Maximum && Enum.Parse<Wide>("-0")==Wide.Zero)checks|=8;
        if(Enum.TryParse<Code>("3",out var unnamed) && (byte)unnamed==3 && !Enum.IsDefined(unnamed))checks|=16;
        if(Enum.Parse<Code>("\u00a0200 \t")==Code.High && !Enum.TryParse<Code>("200\u2003",out _) && Enum.Parse<Code>("\u2003High\u2003")==Code.High)checks|=32;
        if(Enum.Parse<Signed>("-1").ToString("D")=="-1")checks|=64;
        if(Enum.TryParse<Wide>("+00000000000000000000000001",out var one) && (ulong)one==1UL && Enum.Parse<Code>("200 \0\0")==Code.High)checks|=128;
        return checks;
    }
    public static int ParseNames()
    {
        int checks=0;if(Enum.Parse<Code>("High")==Code.High)checks|=1;
        if(Enum.Parse<Code>("high",true)==Code.High && !Enum.TryParse<Code>("high",out _))checks|=2;
        if(Enum.Parse<Flags>(" Read, Write ")==Flags.All)checks|=4;
        if(Enum.TryParse<Flags>("read, WRITE",true,out var flags) && flags==Flags.All)checks|=8;
        if((byte)Enum.Parse<Code>("A, High")==201)checks|=16;
        if(Enum.Parse<Signed>("Negative, Positive")==Signed.Negative)checks|=32;
        if(Enum.Parse<Unicode>("Å")==Unicode.Å && Enum.TryParse<Unicode>("Å",false,out var unicode) && unicode==Unicode.Å)checks|=64;
        if(Enum.Parse<Code>("Alias")==Code.A && Enum.GetName(Enum.Parse<Code>("High"))=="High")checks|=128;
        return checks;
    }
    public static int Errors()
    {
        int checks=0;if(!Enum.TryParse<Code>(null,out var absent) && absent==0)checks|=1;
        try{Enum.Parse<Code>(null!);}catch(ArgumentNullException e){if(e.ParamName=="value")checks|=2;}
        if(!Enum.TryParse<Code>("A, missing",out var partial) && partial==0 && !Enum.TryParse<Code>("",out _) && !Enum.TryParse<Code>("A,",out _))checks|=4;
        try{Enum.Parse<Code>("256");}catch(OverflowException){checks|=8;}
        if(!Enum.TryParse<Code>("-1",out var negative) && negative==0 && !Enum.TryParse<Signed>("128",out _))checks|=16;
        try{Enum.Parse<Wide>("18446744073709551616");}catch(OverflowException){checks|=32;}
        try{Enum.Parse<Flags>("Read,");}catch(ArgumentException){checks|=64;}
        if(!Enum.TryParse<Code>("0x01",out _) && !Enum.TryParse<Code>("+ 1",out _) && !Enum.TryParse<Code>("999999999999999999999999999999999",out _))checks|=128;
        return checks;
    }
    public static int InvalidType()=>Enum.Parse<int>("1");
}
