using System;
namespace MathTests;
public static class Cases
{
    static void Check(bool value){if(!value)throw new InvalidOperationException("math contract");}
    static bool Near(double actual,double expected)=>Math.Abs(actual-expected)<=Math.Abs(expected)*1e-14;
    static long Bits(double value)=>BitConverter.DoubleToInt64Bits(value);
    public static int Basic()
    {
        Check(Math.Sqrt(9)==3 && Math.Pow(2,10)==1024 && Math.Exp(0)==1 && Math.Log(1)==0);
        Check(Near(Math.Sqrt(2),1.4142135623730951));
        Check(Near(Math.Exp(-1),0.36787944117144233));
        Check(Near(Math.Log(2),0.6931471805599453));
        Check(Near(Math.Log(Math.E),1));
        Check(Near(Math.Exp(Math.Log(123.456)),123.456));
        Check(Math.Exp(709)>8e307 && double.IsFinite(Math.Exp(709)));
        Check(Math.Exp(710)==double.PositiveInfinity);
        return 255;
    }
    public static int Edges()
    {
        double negativeZero=BitConverter.Int64BitsToDouble(long.MinValue);
        Check(Bits(Math.Sqrt(negativeZero))==long.MinValue);
        Check(double.IsNaN(Math.Sqrt(-1)) && double.IsNaN(Math.Sqrt(double.NegativeInfinity)));
        Check(Math.Sqrt(double.PositiveInfinity)==double.PositiveInfinity);
        Check(Math.Log(0)==double.NegativeInfinity && double.IsNaN(Math.Log(-1)));
        Check(Math.Log(double.PositiveInfinity)==double.PositiveInfinity);
        Check(double.IsNaN(Math.Exp(double.NaN)) && Math.Exp(double.NegativeInfinity)==0);
        Check(Math.Exp(double.PositiveInfinity)==double.PositiveInfinity);
        Check(Math.Pow(double.NaN,0)==1 && Math.Pow(1,double.NaN)==1 && Math.Pow(-1,double.PositiveInfinity)==1);
        Check(Math.Pow(negativeZero,-3)==double.NegativeInfinity);
        Check(Bits(Math.Pow(negativeZero,3))==long.MinValue && Bits(Math.Pow(negativeZero,2))==0);
        Check(Math.Pow(double.NegativeInfinity,3)==double.NegativeInfinity);
        Check(double.IsNaN(Math.Pow(-2,0.5)));
        Check(Math.Exp(-745)==double.Epsilon);
        return 255;
    }
}
