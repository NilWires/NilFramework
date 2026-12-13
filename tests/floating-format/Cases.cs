using System;
namespace FloatingFormatting;
public static class Cases
{
    public static int NoText(){double value=1.25;return value*2==2.5?255:-1;}
    public static int TextOnly()=>0.1.ToString()=="0.1"?255:-1;
    private static string Generic<T>(T value)=>value!.ToString()!;
    private static string Formatted<T>(T value)=>$"{value:F2}";
    public static int Paths()
    {
        int flags=0;double d=1.25;float f=-2.5f;object boxed=d;
        if(d.ToString()=="1.25" && f.ToString()=="-2.5")flags|=1;
        if(boxed.ToString()=="1.25" && Generic(d)=="1.25" && Generic(f)=="-2.5")flags|=2;
        if($"a{d:F3}/{f:E2}"=="a1.250/-2.50E+000")flags|=4;
        if(Formatted(d)=="1.25" && Formatted(f)=="-2.50")flags|=8;
        double? nullable=d;if(nullable.ToString()=="1.25" && Generic(nullable)=="1.25")flags|=16;
        if(double.NaN.ToString("X")=="NaN" && double.NegativeInfinity.ToString("X")=="-Infinity")flags|=32;
        if(BitConverter.Int64BitsToDouble(long.MinValue).ToString()=="-0" && BitConverter.Int32BitsToSingle(int.MinValue).ToString("F2")=="-0.00")flags|=64;
        if(d.ToString((string?)null)=="1.25" && f.ToString("")=="-2.5")flags|=128;
        return flags;
    }
    public static int Errors()
    {
        int flags=0;double d=1.25;
        try{d.ToString("X");}catch(FormatException){flags|=1;}
        try{d.ToString("F100");}catch(FormatException){flags|=2;}
        try{d.ToString("G-1");}catch(FormatException){flags|=4;}
        try{d.ToString("0.00");}catch(FormatException){flags|=8;}
        if(d.ToString("F99").Length==101)flags|=16;
        if(d.ToString("R3")=="1.25")flags|=32;
        if(d.ToString("G00")=="1.25")flags|=64;
        if(d.ToString("F0")=="1" && 2.5.ToString("F0")=="2" && 3.5.ToString("F0")=="4")flags|=128;
        return flags;
    }
    public static int Oom()
    {
        string?[] retained=new string?[256];bool failed=false;
        try{for(int i=0;i<retained.Length;i++)retained[i]=double.MaxValue.ToString("F99");}
        catch(OutOfMemoryException){failed=true;}
        for(int i=0;i<retained.Length;i++)retained[i]=null;
        return failed && 1.25.ToString("F2")=="1.25" ? 255 : -1;
    }
}
