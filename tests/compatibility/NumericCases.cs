using System;
using System.Runtime.InteropServices;
namespace NilFramework.Compatibility.Models;

public static class NumericCases
{
    private static long Wide(int a,int b) => ((long)a<<32)|(uint)b;
    private static double Real(int a,int b) => BitConverter.Int64BitsToDouble(Wide(a,b));
    private static int Hash(long value) => (int)value ^ (int)(value>>32);
    private static int HashReal(double value) => double.IsNaN(value) ? 0x7ff80000 : Hash(BitConverter.DoubleToInt64Bits(value));
    private static int HashSingle(float value) => float.IsNaN(value) ? 0x7fc00000 : BitConverter.SingleToInt32Bits(value);
    private static long Identity(long value) => value;
    private static ulong Identity(ulong value) => value;
    private static double Identity(double value) => value;
    private static float Identity(float value) => value;
    public static int WideAdd(int a,int b) => Hash(Identity(Wide(a,b))+Identity(Wide(b,a)));
    public static int WideSubtract(int a,int b) => Hash(Wide(a,b)-Wide(b,a));
    public static int WideMultiply(int a,int b) => Hash(Wide(a,b)*Wide(b,a));
    public static int WideDivide(int a,int b)
    {
        try { long value=b==-1 ? long.MinValue : Wide(a,b); return Hash(value / (long)b); }
        catch(DivideByZeroException) { return 11; } catch(OverflowException) { return 9; }
    }
    public static int WideRemainder(int a,int b)
    {
        try { long value=b==-1 ? long.MinValue : Wide(a,b); return Hash(value % (long)b); }
        catch(DivideByZeroException) { return 11; } catch(OverflowException) { return 9; }
    }
    public static int UnsignedDivide(int a,int b)
    {
        try { return Hash((long)(Identity((ulong)Wide(a,b))/(ulong)(uint)b)); }
        catch(DivideByZeroException) { return 11; }
    }
    public static int UnsignedRemainder(int a,int b)
    {
        try { return Hash((long)((ulong)Wide(a,b)%(ulong)(uint)b)); }
        catch(DivideByZeroException) { return 11; }
    }
    public static int WideChecked(int a,int b)
    {
        try { return Hash(checked(Wide(a,b)+(long)b)); } catch(OverflowException) { return 9; }
    }
    public static int WideCheckedMultiply(int a,int b)
    {
        try { return Hash(checked(Wide(a,b)*(long)b)); } catch(OverflowException) { return 9; }
    }
    public static int UnsignedChecked(int a,int b)
    {
        try { return Hash((long)checked((ulong)Wide(a,b)+(ulong)(uint)b)); } catch(OverflowException) { return 9; }
    }
    public static int UnsignedCheckedMultiply(int a,int b)
    {
        try { return Hash((long)checked((ulong)Wide(a,b)*(ulong)(uint)b)); } catch(OverflowException) { return 9; }
    }
    public static int UnsignedCheckedSubtract(int a,int b)
    {
        try { return Hash((long)checked((ulong)Wide(a,b)-(ulong)(uint)b)); } catch(OverflowException) { return 9; }
    }
    public static int SignedCheckedSubtract(int a,int b)
    {
        try { return Hash(checked(Wide(a,b)-(long)b)); } catch(OverflowException) { return 9; }
    }
    private enum WideEnum : ulong { High=1UL<<63 }
    public static int Enum64(int a,int b) => Hash((long)(((WideEnum)(ulong)Wide(a,b))|WideEnum.High));
    public static int FloatAdd(int a,int b) => HashSingle(Identity((float)a)+Identity((float)b));
    public static int FloatMultiply(int a,int b) => HashSingle((float)a*(float)b);
    public static int FloatDivide(int a,int b) => HashSingle((float)a/(float)b);
    public static int DoubleArithmetic(int a,int b) => HashReal((Identity((double)a)*1.2+(double)b)/2.225);
    public static int DoubleDivide(int a,int b) => HashReal((double)a/(double)b);
    public static int DoubleRemainder(int a,int b) => HashReal((double)a%(double)b);
    public static int FloatNarrow(int a,int b) => HashSingle((float)Real(a,b));
    public static int UnsignedToFloat(int a,int b) => HashSingle((float)(ulong)Wide(a,b));
    public static int UnsignedToDouble(int a,int b) => HashReal((double)(ulong)Wide(a,b));
    public static int SignedToFloat(int a,int b) => HashSingle((float)Wide(a,b));
    public static int SignedToDouble(int a,int b) => HashReal((double)Wide(a,b));
    public static int Comparisons(int a,int b)
    {
        double x=Real(a,b); int result=0;
        if(x==0) result|=1; if(x!=0) result|=2; if(x>0) result|=4; if(x<0) result|=8;
        if(x>=0) result|=16; if(x<=0) result|=32;
        if(double.IsNaN(x)) result|=64; if(double.IsInfinity(x)) result|=128; if(double.IsFinite(x)) result|=256;
        return result;
    }
    public static int ToLong(int a,int b) => Hash(unchecked((long)Real(a,b)));
    public static int ToULong(int a,int b) => Hash((long)unchecked((ulong)Real(a,b)));
    public static int ToInt(int a,int b) => unchecked((int)Real(a,b));
    public static int ToUInt(int a,int b) => (int)unchecked((uint)Real(a,b));
    public static int ToByte(int a,int b) => unchecked((byte)Real(a,b));
    public static int CheckedReal(int a,int b)
    {
        try { return Hash(checked((long)Real(a,b))); } catch(OverflowException) { return 9; }
    }
    public static int CheckedUnsignedReal(int a,int b)
    {
        try { return Hash((long)checked((ulong)Real(a,b))); } catch(OverflowException) { return 9; }
    }
    public static int CheckedIntReal(int a,int b)
    {
        try { return checked((int)Real(a,b)); } catch(OverflowException) { return 9; }
    }
    public static int CheckedByteReal(int a,int b)
    {
        try { return checked((byte)Real(a,b)); } catch(OverflowException) { return 9; }
    }
    public static int CheckedInteger(int a,int b)
    {
        try { return checked((int)Wide(a,b)); } catch(OverflowException) { return 9; }
    }
    public static int CheckedUnsignedInteger(int a,int b)
    {
        try { return Hash((long)checked((ulong)Wide(a,b))); } catch(OverflowException) { return 9; }
    }
    private sealed class Fields { public long Signed; public ulong Unsigned; public float Small; public double Real; }
    private struct Pair { public double Real; public long Wide; public object Reference; }
    private static double cached=1.25;
    public static int Storage(int a,int b)
    {
        var field=new Fields {Signed=Wide(a,b),Unsigned=(ulong)Wide(b,a),Small=(float)a,Real=(double)b};
        var data=new Pair {Real=field.Real,Wide=field.Signed,Reference=field};
        long[] longs={field.Signed,field.Signed+1}; ulong[] unsigned={field.Unsigned};
        double[] reals={field.Real,cached}; float[] singles={field.Small};
        object box=longs[0]; object other=reals[0];
        return Hash((long)box)^Hash((long)unsigned[0])^HashReal((double)other)^HashSingle(singles[0])^HashReal(reals[1])^Hash(data.Wide)^HashReal(data.Real);
    }
    private static void Change(ref long x,ref double y) { x+=12345678901L; y*=1.25; }
    public static int ByRef(int a,int b) { long x=Wide(a,b); double y=b; Change(ref x,ref y); return Hash(x)^HashReal(y); }
    public static int NarrowStorage(int a,int b)
    {
        short[] signed={(short)a,(short)b}; sbyte[] bytes={(sbyte)a,(sbyte)b};
        return signed[0]+signed[1]*1000+bytes[0]+bytes[1]*100000;
    }
    public static int InitializedArrays(int a,int b)
    {
        long[] integers={long.MinValue,long.MaxValue,123456789012345L,-123456789012345L};
        double[] reals={0.25,double.Epsilon,double.MinValue,double.PositiveInfinity};
        float[] singles={0.25f,float.Epsilon,float.MinValue,float.PositiveInfinity};
        return Hash(integers[a&3])^HashReal(reals[b&3])^HashSingle(singles[(a+b)&3]);
    }
    private static ref double First(double[] values) => ref values[0];
    public static int ByRefReturn(int a,int b)
    {
        double[] values={(double)a}; ref double alias=ref First(values);
        _=new long[4]; alias+=b; return HashReal(values[0]);
    }
    private interface IReal { double Get(); }
    private class RealValue : IReal { public double Value; public virtual double Get()=>Value; }
    private sealed class ScaledValue : RealValue { public override double Get()=>Value/2; }
    private static T Generic<T>(T value) => value;
    public static int NumericDispatch(int a,int b)
    {
        IReal value=(a&1)==0 ? new RealValue {Value=Generic((double)b)} : new ScaledValue {Value=Generic((double)b)};
        return HashReal(value.Get())^Hash((long)Generic((ulong)Wide(a,b)))^HashSingle(Generic((float)a));
    }
    public static int Round(int a,int b) => HashReal(Math.Round(Real(a,b)));
    public static int HalfRound(int a,int b) => HashReal(Math.Round((double)a/2));
    public static int Floor(int a,int b) => HashReal(Math.Floor(Real(a,b)));
    public static int Ceiling(int a,int b) => HashReal(Math.Ceiling(Real(a,b)));
    public static int Truncate(int a,int b) => HashReal(Math.Truncate(Real(a,b)));
    public static int MinMax(int a,int b) => HashReal(Math.Min(Real(a,b),-0.0)) ^ HashReal(Math.Max(Real(a,b),0.0));
    public static int Absolute(int a,int b) => HashReal(Math.Abs(Real(a,b)));
    public static int WideText(int a,int b)
    {
        string value=$"{Wide(a,b)}:{(ulong)Wide(b,a)}";
        return value.Length*10000+value[0]*100+value[value.Length-1];
    }
    private sealed class Counter
    {
        public int Value;
        public void Run() { var garbage=new double[3]; garbage[0]=Value; Value+=1; }
        public void Fail() { Value+=2; throw new InvalidOperationException("callback"); }
    }
    public static int ActionTarget(int a,int b)
    {
        var target=new Counter {Value=a}; Action callback=target.Run; callback(); callback(); return target.Value;
    }
    public static int ActionException(int a,int b)
    {
        var target=new Counter {Value=a}; Action callback=target.Fail;
        try { callback(); } catch(InvalidOperationException e) { return e.Message=="callback" ? target.Value : -1; }
        return -2;
    }
#if NILFRAMEWORK_ORACLE
    private static double NativeReal(double a,double b) => a+b/2;
    private static float NativeSingle(float a,float b) => a*1.25f+b;
    private static ulong NativeWide(ulong a,ulong b) => (a*3)^b;
    private static void NativeByRef(ref long a,ref double b) { a=unchecked(a+7); b*=2; }
    private static ulong NativeArray(ulong[] values,int count) { ulong sum=0; for(int i=0;i<count;i++) sum+=values[i]; values[0]+=9; return sum; }
#else
    [DllImport("nilframework",EntryPoint="hex_numeric_real",CallingConvention=CallingConvention.Cdecl)] private static extern double NativeReal(double a,double b);
    [DllImport("nilframework",EntryPoint="hex_numeric_single",CallingConvention=CallingConvention.Cdecl)] private static extern float NativeSingle(float a,float b);
    [DllImport("nilframework",EntryPoint="hex_numeric_wide",CallingConvention=CallingConvention.Cdecl)] private static extern ulong NativeWide(ulong a,ulong b);
    [DllImport("nilframework",EntryPoint="hex_numeric_byref",CallingConvention=CallingConvention.Cdecl)] private static extern void NativeByRef(ref long a,ref double b);
    [DllImport("nilframework",EntryPoint="hex_numeric_array",CallingConvention=CallingConvention.Cdecl)] private static extern ulong NativeArray(ulong[] values,int count);
#endif
    public static int Native(int a,int b) => HashReal(NativeReal(a,b)) ^ Hash((long)NativeWide((ulong)Wide(a,b),(ulong)(uint)b));
    public static int NativeFloat(int a,int b) => HashSingle(NativeSingle(a,b));
    public static int NativeRefs(int a,int b) { long x=Wide(a,b); double y=b; NativeByRef(ref x,ref y); return Hash(x)^HashReal(y); }
    public static int NativeArrayRefs(int a,int b)
    {
        long[] x={Wide(a,b)}; double[] y={(double)b}; NativeByRef(ref x[0],ref y[0]); return Hash(x[0])^HashReal(y[0]);
    }
    public static int NativeArrayData(int a,int b)
    {
        ulong[] values={(ulong)Wide(a,b),(ulong)Wide(b,a)}; ulong sum=NativeArray(values,2); return Hash((long)sum)^Hash((long)values[0]);
    }
}
