using System;
using System.Collections;
using System.Collections.Generic;
namespace ValueArrayViews;
public static class Cases
{
    private enum E8:byte{Zero} private enum ES8:sbyte{Zero}
    private enum E16:ushort{Zero,Maximum=ushort.MaxValue} private enum ES16:short{Zero}
    private enum E32:int{Zero,Negative=-1} private enum EU32:uint{Zero,Maximum=uint.MaxValue}
    private static int Mask(object array)
    {
        int cast=0,interfaces=0;
        if(array is bool[])cast|=1;if(array is byte[])cast|=2;if(array is sbyte[])cast|=4;if(array is char[])cast|=8;
        if(array is short[])cast|=16;if(array is ushort[])cast|=32;if(array is int[])cast|=64;if(array is uint[])cast|=128;
        if(array is long[])cast|=256;if(array is ulong[])cast|=512;if(array is float[])cast|=1024;if(array is double[])cast|=2048;
        if(array is E8[])cast|=4096;if(array is ES8[])cast|=8192;if(array is E16[])cast|=16384;if(array is ES16[])cast|=32768;
        if(array is E32[])cast|=65536;if(array is EU32[])cast|=131072;
        if(array is IList<bool>)interfaces|=1;if(array is IList<byte>)interfaces|=2;if(array is IList<sbyte>)interfaces|=4;if(array is IList<char>)interfaces|=8;
        if(array is IList<short>)interfaces|=16;if(array is IList<ushort>)interfaces|=32;if(array is IList<int>)interfaces|=64;if(array is IList<uint>)interfaces|=128;
        if(array is IList<long>)interfaces|=256;if(array is IList<ulong>)interfaces|=512;if(array is IList<float>)interfaces|=1024;if(array is IList<double>)interfaces|=2048;
        if(array is IList<E8>)interfaces|=4096;if(array is IList<ES8>)interfaces|=8192;if(array is IList<E16>)interfaces|=16384;if(array is IList<ES16>)interfaces|=32768;
        if(array is IList<E32>)interfaces|=65536;if(array is IList<EU32>)interfaces|=131072;
        return cast==interfaces?cast:-1;
    }
    public static int Bool()=>Mask(new bool[1]);public static int Byte()=>Mask(new byte[1]);public static int SByte()=>Mask(new sbyte[1]);public static int Char()=>Mask(new char[1]);
    public static int Short()=>Mask(new short[1]);public static int UShort()=>Mask(new ushort[1]);public static int Int()=>Mask(new int[1]);public static int UInt()=>Mask(new uint[1]);
    public static int Long()=>Mask(new long[1]);public static int ULong()=>Mask(new ulong[1]);public static int Float()=>Mask(new float[1]);public static int Double()=>Mask(new double[1]);
    public static int EnumByte()=>Mask(new E8[1]);public static int EnumSByte()=>Mask(new ES8[1]);public static int EnumShort()=>Mask(new ES16[1]);public static int EnumUShort()=>Mask(new E16[1]);
    public static int EnumInt()=>Mask(new E32[1]);public static int EnumUInt()=>Mask(new EU32[1]);
    public static int Writes()
    {
        int checks=0;int[] source=new[]{-1,2};uint[] view=(uint[])(object)source;if(object.ReferenceEquals(source,view) && view[0]==uint.MaxValue)checks|=1;
        view[1]=uint.MaxValue;if(source[1]==-1)checks|=2;
        IList<EU32> enums=(IList<EU32>)(object)source;enums[0]=EU32.Maximum;if(enums[0]==EU32.Maximum && enums.Contains(EU32.Maximum) && enums.IndexOf(EU32.Maximum)==0)checks|=4;
        sbyte[] signed=new sbyte[]{-1,0,1};IList<byte> bytes=(IList<byte>)(object)signed;bytes[1]=200;if(bytes[0]==255 && signed[1]==-56 && signed[2]==1)checks|=8;
        short[] words=new short[]{-1};IList<E16> wide=(IList<E16>)(object)words;if(wide[0]==E16.Maximum){wide[0]=(E16)32768;if(words[0]==short.MinValue)checks|=16;}
        if((object)new List<int>() is not IList<uint> && (object)new bool[1] is not byte[] && (object)new char[1] is not ushort[])checks|=32;
        var collection=(ICollection<uint>)(object)source;uint[] copy=new uint[2];collection.CopyTo(copy,0);try{collection.Clear();}catch(NotSupportedException){if(copy[0]==uint.MaxValue && collection.IsReadOnly)checks|=64;}
        ref uint alias=ref view[0];alias=7;if(source[0]==7)checks|=128;
        return checks;
    }
    public static int Enumeration()
    {
        int checks=0;int[] source=new[]{-1,2};IEnumerable<uint> sequence=(IEnumerable<uint>)(object)source;ulong sum=0;foreach(uint value in sequence)sum+=value;if(sum==4294967297UL)checks|=1;
        var iterator=sequence.GetEnumerator();try{_=iterator.Current;}catch(InvalidOperationException){checks|=2;}
        iterator.MoveNext();object typed=((IEnumerator)iterator).Current!;if(typed is uint && typed is not int && (uint)typed==uint.MaxValue)checks|=4;
        var raw=((IEnumerable)(object)source).GetEnumerator();raw.MoveNext();if(raw.Current is int && raw.Current is not uint)checks|=8;
        ((IList<uint>)(object)source)[0]=3;((IEnumerator)iterator).Reset();if(iterator.MoveNext() && iterator.Current==3)checks|=16;
        IEnumerable<EU32> enums=(IEnumerable<EU32>)(object)new E32[]{E32.Negative};var e=enums.GetEnumerator();e.MoveNext();object box=e.Current;if(box is EU32 && box is not E32 && e.Current==EU32.Maximum)checks|=32;
        long[] data=new[]{long.MinValue};IList<ulong> longs=(IList<ulong>)(object)data;if(longs[0]==9223372036854775808UL){longs[0]=ulong.MaxValue;if(data[0]==-1)checks|=64;}
        if((object)source is IReadOnlyList<E32> && ((IReadOnlyList<E32>)(object)source)[1]==(E32)2)checks|=128;
        return checks;
    }
    public static int Bounds()
    {
        int checks=0;IList<uint> list=(IList<uint>)(object)new int[1];
        try{_=list[-1];}catch(ArgumentOutOfRangeException e){if(e.ParamName=="index")checks|=1;}
        try{list[1]=1;}catch(ArgumentOutOfRangeException){checks|=2;}
        IList<object> references=(IList<object>)(object)new string[1];try{_=references[1];}catch(ArgumentOutOfRangeException){checks|=4;}
        try{references[1]=new object();}catch(ArgumentOutOfRangeException){checks|=8;}
        try{references[0]=new object();}catch(ArrayTypeMismatchException){checks|=16;}
        try{_=((long[])(object)new int[1]);}catch(InvalidCastException){checks|=32;}
        try{list.Add(2);}catch(NotSupportedException){checks|=64;}
        var enumerator=((IEnumerable<uint>)list).GetEnumerator();enumerator.MoveNext();enumerator.MoveNext();try{_=enumerator.Current;}catch(InvalidOperationException){checks|=128;}
        return checks;
    }
}
