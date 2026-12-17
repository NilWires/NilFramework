using System;
using System.Runtime.InteropServices;
namespace NativeIntegerTests;
public static class Cases
{
    private struct Pair {public nint Signed;public nuint Unsigned;}
    private enum Code {One=1}
    [DllImport("nilframework",EntryPoint="native_integer_echo",CallingConvention=CallingConvention.Cdecl)]private static extern nint Echo(nint value);
    [DllImport("nilframework",EntryPoint="native_unsigned_echo",CallingConvention=CallingConvention.Cdecl)]private static extern nuint EchoUnsigned(nuint value);
    private static void Write(ref nint value,nint next){value=next;}
    private static void Write(ref nuint value,nuint next){value=next;}
    public static int Arithmetic()
    {
        int flags=0;nint x=-9,y=3;nuint u=42,v=5;
        if(x+y== -6 && x-y== -12 && x*y== -27 && x/y== -3 && x%y==0)flags|=1;
        if(x+1== -8 && 1+x== -8 && x-1== -10)flags|=2;
        if((x&y)==3 && (x|y)== -9 && (x^y)== -12)flags|=4;
        if(-x==9 && ~y== -4 && (x>>2)== -3)flags|=8;
        if(u/v==8 && u%v==2 && (u<<2)==168 && (u>>2)==10)flags|=16;
        if(x<y && y>x && u>v && u>=42 && v<=5)flags|=32;
        if((y<<(IntPtr.Size*8))==3 && (y<<(IntPtr.Size*8-1))==nint.MinValue)flags|=64;
        if(nint.Zero==0 && nuint.Zero==0 && IntPtr.Size==UIntPtr.Size && (IntPtr.Size==4 || IntPtr.Size==8))flags|=128;
        return flags;
    }
    public static int ArrayAndGenerics()
    {
        int flags=0;object array=new nint[]{-1,2};
        if(array is nuint[] && ((nuint[])array)[0]==nuint.MaxValue)flags|=1;
        if(array is not long[] && array is not int[])flags|=2;
        var unsigned=new nuint[2];Array.Copy((nint[])array,unsigned,2);if(unsigned[0]==nuint.MaxValue && unsigned[1]==2)flags|=4;
        try{Array.Copy((nint[])array,new long[2],2);}catch(ArrayTypeMismatchException){flags|=8;}
        Func<nint,nint> next=value=>value+1;if(next(41)==42)flags|=16;
        if(GenericType((nint)5)==typeof(IntPtr) && GenericType((nuint)5)==typeof(UIntPtr))flags|=32;
        nint value=123;if(value.Equals((nint)123) && value.GetHashCode()==((object)value).GetHashCode())flags|=64;
        var nullable=new nint?[]{null,4};if(!nullable[0].HasValue && nullable[1].Value==4)flags|=128;
        return flags;
    }
    private static Type GenericType<T>(T value)=>value!.GetType();
    public static int Collections()
    {
        int flags=0;var signed=new nint[]{3,-2,1};Array.Sort(signed);if(signed[0]== -2 && signed[2]==3)flags|=1;
        var unsigned=new nuint[]{nuint.MaxValue,0,1};Array.Sort(unsigned);if(unsigned[0]==0 && unsigned[2]==nuint.MaxValue)flags|=2;
        if(System.Collections.Generic.Comparer<nuint>.Default.Compare(nuint.MaxValue,0)>0)flags|=4;
        if(System.Collections.Generic.Comparer<nint>.Default.Compare(-1,0)<0)flags|=8;
        var map=new System.Collections.Generic.Dictionary<nint,string>();map[-1]="negative";map[42]="answer";if(map[-1]=="negative" && map[42]=="answer")flags|=16;
        var optional=new nuint?[]{nuint.MaxValue,null,0};Array.Sort(optional);if(!optional[0].HasValue && optional[1].Value==0 && optional[2].Value==nuint.MaxValue)flags|=32;
        if(System.Collections.Generic.EqualityComparer<nint>.Default.Equals(-1,-1) && !System.Collections.Generic.EqualityComparer<nint>.Default.Equals(-1,1))flags|=64;
        var list=new System.Collections.Generic.List<nuint>();list.Add(nuint.MaxValue);list.Add(0);list.Sort();if(list[0]==0 && list[1]==nuint.MaxValue)flags|=128;
        return flags;
    }
    public static int Conversions()
    {
        int flags=0;long bits=0x1122334455667788L;nint signed=unchecked((nint)bits);
        if((long)signed==(IntPtr.Size==8?bits:0x55667788L))flags|=1;
        if(unchecked((nuint)ulong.MaxValue)==nuint.MaxValue && unchecked((nint)ulong.MaxValue)== -1)flags|=2;
        if((double)(nint)(-123)== -123 && (nint)123.75==123)flags|=4;
        if(new IntPtr(-42).ToInt64()== -42 && new UIntPtr(42U).ToUInt64()==42UL)flags|=8;
        if((nint)int.MaxValue==int.MaxValue && (nuint)uint.MaxValue==uint.MaxValue)flags|=16;
        nint negative=-1;try{_=checked((nuint)negative);}catch(OverflowException){flags|=32;}
        if(IntPtr.Size==8){if(checked((nint)long.MaxValue)==nint.MaxValue)flags|=64;}
        else{try{_=checked((nint)bits);}catch(OverflowException){flags|=64;}}
        nint value=300;if(value.ToInt32()==300 && new UIntPtr(300U).ToUInt32()==300)flags|=128;
        return flags;
    }
    public static int Storage()
    {
        int flags=0;var values=new nint[]{1,-2,3};Write(ref values[1],-700);if(values[0]==1 && values[1]== -700 && values[2]==3)flags|=1;
        var unsigned=new nuint[]{0,1,nuint.MaxValue};Write(ref unsigned[1],1234);if(unsigned[1]==1234 && unsigned[2]==nuint.MaxValue)flags|=2;
        var pair=new Pair{Signed=-1,Unsigned=nuint.MaxValue};Write(ref pair.Signed,99);if(pair.Signed==99 && pair.Unsigned==nuint.MaxValue)flags|=4;
        object boxed=(nint)(-42);if(boxed is nint && boxed is not long && boxed is not int && (nint)boxed== -42)flags|=8;
        object boxedUnsigned=nuint.MaxValue;if(boxedUnsigned is nuint && boxedUnsigned is not ulong && (nuint)boxedUnsigned==nuint.MaxValue)flags|=16;
        if(boxed.GetType()==typeof(IntPtr) && boxedUnsigned.GetType()==typeof(UIntPtr) && typeof(nint).Name=="IntPtr")flags|=32;
        var copied=new object[3];Array.Copy(values,copied,3);if(copied[1] is nint && (nint)copied[1]== -700)flags|=64;
        nint? nullable=-4;if(nullable.Value== -4 && ((object)nullable).GetType()==typeof(IntPtr))flags|=128;
        return flags;
    }
    public static int Errors()
    {
        int flags=0;nint maximum=nint.MaxValue,minimum=nint.MinValue;nuint unsigned=nuint.MaxValue;
        try{_=checked(maximum+1);}catch(OverflowException){flags|=1;}
        try{_=checked(minimum-1);}catch(OverflowException){flags|=2;}
        try{_=checked(unsigned+1);}catch(OverflowException){flags|=4;}
        nint zero=0;try{_=maximum/zero;}catch(DivideByZeroException){flags|=8;}
        nint minus=-1;try{_=minimum/minus;}catch(OverflowException){flags|=16;}
        try{Enum.GetName(typeof(Code),(nint)1);}catch(ArgumentException e){if(e.ParamName=="value")flags|=32;}
        try{Enum.IsDefined(typeof(Code),(nint)1);}catch(InvalidOperationException){flags|=64;}
        try{_=valuesAt(new nint[1],-1);}catch(IndexOutOfRangeException){flags|=128;}
        return flags;
    }
    private static nint valuesAt(nint[] values,int index)=>values[index];
    public static int Overflow()
    {
        int flags=224;
        if(IntPtr.Size==8)
        {
            try{_=new IntPtr(long.MaxValue).ToInt32();}catch(OverflowException){flags|=1;}
            try{_=new IntPtr(long.MinValue).ToInt32();}catch(OverflowException){flags|=2;}
            try{_=new UIntPtr(ulong.MaxValue).ToUInt32();}catch(OverflowException){flags|=4;}
            if(new IntPtr(int.MinValue).ToInt32()==int.MinValue)flags|=8;
            if(new UIntPtr(uint.MaxValue).ToUInt32()==uint.MaxValue)flags|=16;
        }
        else
        {
            try{_=new IntPtr(long.MaxValue);}catch(OverflowException){flags|=1;}
            try{_=new IntPtr(long.MinValue);}catch(OverflowException){flags|=2;}
            try{_=new UIntPtr(ulong.MaxValue);}catch(OverflowException){flags|=4;}
            if(new IntPtr((long)int.MinValue).ToInt32()==int.MinValue)flags|=8;
            if(new UIntPtr((ulong)uint.MaxValue).ToUInt32()==uint.MaxValue)flags|=16;
        }
        return flags;
    }
    public static int MinMax()
    {
        // The top bit is set: an unsigned value that a signed comparison would order below 3.
        int flags=0;nuint big=nuint.MaxValue-1,small=3;
        if(Math.Min(big,small)==small)flags|=1;
        if(Math.Max(big,small)==big)flags|=2;
        if(Math.Min(small,big)==small)flags|=4;
        nint low=-2,high=3;
        if(Math.Min(low,high)==low)flags|=8;
        if(Math.Max(low,high)==high)flags|=16;
        if(Math.Max(small,big)==big)flags|=32;
        if(Math.Min(high,low)==low)flags|=64;
        if(Math.Max(high,low)==high)flags|=128;
        return flags;
    }
    public static int NativeIndices()
    {
        int flags=0;nint length=3,index=1;var values=new int[length];values[index]=42;if(values[index]==42)flags|=1;
        nuint unsigned=2;values[unsigned]=99;if(values[unsigned]==99)flags|=2;
        ref int item=ref values[index];item=7;if(values[1]==7)flags|=4;
        nint negative=-1;try{_=values[negative];}catch(IndexOutOfRangeException){flags|=8;}
        try{values[nuint.MaxValue]=1;}catch(OverflowException){flags|=16;}
        int[]? missing=null;try{_=missing![nuint.MaxValue];}catch(OverflowException){flags|=32;}
        try{_=new int[negative];}catch(OverflowException){flags|=64;}
        var words=new nint[length];Write(ref words[index],-11);if(words[index]== -11)flags|=128;
        return flags;
    }
    public static unsafe int SizeAndInterop()
    {
        int flags=0;if(sizeof(nint)==IntPtr.Size && sizeof(nuint)==UIntPtr.Size)flags|=1;
        if(sizeof(byte)==1 && sizeof(short)==2 && sizeof(long)==8)flags|=2;
        if(Echo(-12345)== -12345)flags|=4;
        if(EchoUnsigned(nuint.MaxValue)==nuint.MaxValue)flags|=8;
        if(((nint)(-123)).ToString()=="-123")flags|=16;
        if(nuint.MaxValue.ToString()==(UIntPtr.Size==8?"18446744073709551615":"4294967295"))flags|=32;
        if(((object)(nint)(-42)).ToString()=="-42")flags|=64;
        if(((object)nuint.MaxValue).ToString()==(UIntPtr.Size==8?"18446744073709551615":"4294967295"))flags|=128;
        return flags;
    }
}
