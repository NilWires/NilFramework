namespace System;

// Reachable scalar conversions required by nanoFramework sensor drivers.
public static partial class Convert
{
    public static byte ToByte(bool value) => value ? (byte)1 : (byte)0;
    public static bool ToBoolean(byte value) => value != 0;
    public static char ToChar(ushort value)=>(char)value;
    public static DateTime ToDateTime(string value)=>DateTime.Parse(value);
    public static double ToDouble(string? value)=>value==null?0:double.Parse(value);
    public static float ToSingle(string? value)=>value==null?0:float.Parse(value);
    public static sbyte ToSByte(string? value)=>value==null?(sbyte)0:sbyte.Parse(value);
    public static byte ToByte(string? value)=>value==null?(byte)0:byte.Parse(value);
    public static short ToInt16(string? value)=>value==null?(short)0:short.Parse(value);
    public static ushort ToUInt16(string? value)=>value==null?(ushort)0:ushort.Parse(value);
    public static uint ToUInt32(string? value)=>value==null?0:uint.Parse(value);
    public static ulong ToUInt64(string? value)=>value==null?0:ulong.Parse(value);
    public static int ToInt32(string? value) => value == null ? 0 : int.Parse(value);
    public static long ToInt64(string? value) => value == null ? 0 : long.Parse(value);
    public static sbyte ToSByte(string? value,int fromBase=10){int n=ToInt32(value,fromBase);if(fromBase==10?(n<sbyte.MinValue || n>sbyte.MaxValue):unchecked((uint)n)>byte.MaxValue)throw new OverflowException();return unchecked((sbyte)n);}
    public static byte ToByte(string? value,int fromBase=10){uint n=ToUInt32(value,fromBase);if(n>byte.MaxValue)throw new OverflowException();return (byte)n;}
    public static short ToInt16(string? value,int fromBase=10){int n=ToInt32(value,fromBase);if(fromBase==10?(n<short.MinValue || n>short.MaxValue):unchecked((uint)n)>ushort.MaxValue)throw new OverflowException();return unchecked((short)n);}
    public static ushort ToUInt16(string? value,int fromBase=10){uint n=ToUInt32(value,fromBase);if(n>ushort.MaxValue)throw new OverflowException();return (ushort)n;}
    public static int ToInt32(string? value, int fromBase=10) => unchecked((int)ParseRadixBits(value,fromBase,32,true));
    public static long ToInt64(string? value, int fromBase=10) => unchecked((long)ParseRadixBits(value,fromBase,64,true));
    public static uint ToUInt32(string? value,int fromBase=10)=>(uint)ParseRadixBits(value,fromBase,32,false);
    public static ulong ToUInt64(string? value,int fromBase=10)=>ParseRadixBits(value,fromBase,64,false);
    private static ulong ParseRadixBits(string? value, int fromBase, int bits,bool signed)
    {
        if (fromBase!=2 && fromBase!=8 && fromBase!=10 && fromBase!=16)
            throw new ArgumentException("Base must be 2, 8, 10 or 16.", nameof(fromBase));
        if (value==null) return 0;
        int i=0;bool negative=false;
        if (value.Length==0) throw new ArgumentOutOfRangeException(nameof(value));
        if (value[0]=='-' || value[0]=='+') {
            negative=value[0]=='-';i++;
            if(negative && fromBase!=10)throw new ArgumentException("Non-decimal numbers cannot have a minus sign.");
            if(negative && !signed)throw new OverflowException();
        }
        if(fromBase==16 && i+1<value.Length && value[i]=='0' && (value[i+1]=='x'||value[i+1]=='X'))i+=2;
        if(i==value.Length)throw new FormatException("No digits.");
        ulong limit=bits==32 ? (negative?2147483648UL:uint.MaxValue) : (negative?9223372036854775808UL:ulong.MaxValue);
        ulong n=0;
        for(;i<value.Length;i++){
            char c=value[i];int d=c>='0'&&c<='9'?c-'0':c>='a'&&c<='f'?c-'a'+10:c>='A'&&c<='F'?c-'A'+10:-1;
            if(d<0 || d>=fromBase)throw new FormatException("Invalid digit.");
            if(n>limit/(uint)fromBase || n==limit/(uint)fromBase && (uint)d>limit%(uint)fromBase)throw new OverflowException();
            n=n*(uint)fromBase+(uint)d;
        }
        if(fromBase==10 && signed){
            ulong signedLimit=bits==32 ? (negative?2147483648UL:2147483647UL) : (negative?9223372036854775808UL:9223372036854775807UL);
            if(n>signedLimit)throw new OverflowException();
        }
        return negative?unchecked(0UL-n):n;
    }
}
