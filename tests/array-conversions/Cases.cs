using System;
using System.Collections;
namespace ArrayConversions;
public static class Cases
{
    private sealed class Holder {public object[] Items=null!;}
    private static object[] global=null!;
    private static ref object FieldRef(Holder holder) => ref holder.Items[0];
    private static ref object StaticRef() => ref global[0];
    public static int Errors()
    {
        int checks=0;int[] source=new[]{7};string[] incompatible=new string[1];
        try{Array.Copy(source,-1,incompatible,0,0);}catch(ArgumentOutOfRangeException){checks|=1;}
        try{Array.Copy(source,int.MaxValue,incompatible,0,0);}catch(ArgumentException){checks|=2;}
        try{Array.Copy(source,incompatible,0);}catch(ArrayTypeMismatchException){checks|=4;}
        try{Array.Copy(null!,incompatible,-1);}catch(ArgumentNullException){checks|=8;}
        object[] boxed=new object[]{7};long[] longs=new long[1];
        try{Array.Copy(boxed,longs,1);}catch(InvalidCastException){if(longs[0]==0)checks|=16;}
        object[] objects=new object[]{"first",new object()};string[] destination=new string[2];object[] covariant=destination;
        var collection=(System.Collections.Generic.ICollection<object>)(object)objects;
        try{collection.CopyTo(covariant,0);}catch(InvalidCastException){if(destination[0]=="first" && destination[1]==null)checks|=32;}
        try{Store(destination,new object());}catch(ArrayTypeMismatchException e){if(e.Message=="Attempted to access an element as a type incompatible with the array.")checks|=64;}
        Array.Copy(boxed,longs,0);if(longs[0]==0)checks|=128;
        return checks;
    }
    // The model harness uses an 8 KiB arena for this entry.
    public static int CopyOom()
    {
        int[] source=new int[512];object[] target=new object[512];source[0]=17;
        bool failed=false;try{Array.Copy(source,target,source.Length);}catch(OutOfMemoryException){failed=true;}
        bool prefix=target[0] is int && (int)target[0]==17;
        for(int i=0;i<target.Length;i++)target[i]=null!;
        object recovered=new object();
        return failed && prefix && recovered!=null ? 255 : -1;
    }
    private static ref object Element(object[] array) => ref array[0];
    private static void Store(object[] array,object value) {array[0]=value;}
    public static int Covariance()
    {
        int checks=0;
        string[] original=new[]{"one","two"};object[] view=original;
        if(object.ReferenceEquals(view,original) && (string)view[1]=="two" && ((object)view) is string[] && !(((object)new object[1]) is string[])) checks|=1;
        Store(view,"changed");if(original[0]=="changed")checks|=2;
        try{Store(view,new object());}catch(ArrayTypeMismatchException){if(original[0]=="changed")checks|=4;}
        int refused=0;
        try{Element(view)=new object();}catch(ArrayTypeMismatchException){refused++;}
        var holder=new Holder{Items=original};global=original;
        try{FieldRef(holder)=new object();}catch(ArrayTypeMismatchException){refused++;}
        try{StaticRef()=new object();}catch(ArrayTypeMismatchException){refused++;}
        if(refused==3)checks|=8;
        object[] exact=new object[1];Element(exact)="ok";if((string)exact[0]=="ok")checks|=16;
        string[][] nested=new[]{original};object[][] nestedView=nested;
        Array[] general=nested;
        if(object.ReferenceEquals(nested,nestedView) && (string)nestedView[0][0]=="changed" && general[0] is string[] && ((object)original) is Array)checks|=32;
        try{nestedView[0]=new object[1];}catch(ArrayTypeMismatchException){checks|=64;}
        view[0]=null!;if(original[0]==null)checks|=128;
        return checks;
    }
    public static int CopyReferences()
    {
        int checks=0;
        string[] source=new[]{"a","b","c"};object[] target=new object[4];
        ((ICollection)(object)source).CopyTo(target,1);Array asArray=source;object[] second=new object[3];asArray.CopyTo(second,0);
        if((string)target[1]=="a" && (string)target[3]=="c" && (string)second[2]=="c")checks|=1;
        string[] strings=new string[4];Array.Copy(target,strings,4);string[] identity=new string[4];Array.Copy(strings,identity,4);
        if(strings[0]==null && strings[3]=="c" && identity[0]==null && identity[3]=="c")checks|=2;
        object[] bad=new object[]{"first",new object(),"last"};string[] partial=new string[3];
        try{Array.Copy(bad,partial,3);}catch(InvalidCastException){if(partial[0]=="first" && partial[1]==null)checks|=4;}
        Array.Copy(source,0,source,1,2);if(source[0]=="a" && source[1]=="a" && source[2]=="b")checks|=8;
        Array.Copy(source,1,source,0,2);if(source[0]=="a" && source[1]=="b" && source[2]=="b")checks|=16;
        try{Array.Copy(null!,target,0);}catch(ArgumentNullException){checks|=32;}
        try{Array.Copy(source,target,-1);}catch(ArgumentOutOfRangeException){checks|=64;}
        try{Array.Copy(source,0,target,3,2);}catch(ArgumentException){checks|=128;}
        return checks;
    }
    private struct Value { public int Number;public string Text; }
    public static int Boxing()
    {
        int checks=0;
        int[] source=new[]{7,9};object[] target=new object[2];((ICollection)(object)source).CopyTo(target,0);
        if(target[0] is int && (int)target[0]==7)checks|=1;
        int[] restored=new int[2];Array.Copy(target,restored,2);if(restored[1]==9)checks|=2;
        object[] wrong=new object[]{null!};try{Array.Copy(wrong,restored,1);}catch(InvalidCastException){checks|=4;}
        int?[] optional=new int?[1];Array.Copy(wrong,optional,1);if(!optional[0].HasValue)checks|=8;
        var records=new[]{new Value{Number=17,Text="rooted"}};object[] boxed=new object[1];Array.Copy(records,boxed,1);
        for(int i=0;i<12;i++){object[] temporary=new object[8];temporary[0]=new object();}
        var copy=new Value[1];Array.Copy(boxed,copy,1);if(copy[0].Number==17 && copy[0].Text=="rooted")checks|=16;
        Value[] direct=new Value[1];Array.Copy(records,direct,1);if(direct[0].Text=="rooted")checks|=32;
        try{Array.Copy(source,new string[2],0);}catch(ArrayTypeMismatchException){checks|=64;}
        int?[] nulls=new int?[]{null,23};object[] boxedNulls=new object[2];Array.Copy(nulls,boxedNulls,2);if(boxedNulls[0]==null && (int)boxedNulls[1]==23)checks|=128;
        return checks;
    }
    private enum Wide:int { Negative=-1,Three=3 }
    public static int Numbers()
    {
        int checks=0;
        int[] signed=new[]{-1,int.MaxValue};long[] wide=new long[2];Array.Copy(signed,wide,2);if(wide[0]==-1 && wide[1]==int.MaxValue)checks|=1;
        uint[] unsigned=new[]{uint.MaxValue};long[] positive=new long[1];Array.Copy(unsigned,positive,1);if(positive[0]==4294967295L)checks|=2;
        double[] real=new double[2];Array.Copy(signed,real,2);if(real[0]==-1 && real[1]==int.MaxValue)checks|=4;
        sbyte[] small=new sbyte[]{-1};byte[] bits=new byte[1];Array.Copy(small,bits,1);if(bits[0]==255)checks|=8;
        var enums=new Wide[2];Array.Copy(signed,enums,2);if(enums[0]==Wide.Negative)checks|=16;
        float[] singles=new float[]{1.25f};double[] doubles=new double[1];Array.Copy(singles,doubles,1);if(doubles[0]==1.25)checks|=32;
        try{Array.Copy(wide,signed,0);}catch(ArrayTypeMismatchException){checks|=64;}
        ushort[] utf=new ushort[]{65};char[] chars=new char[1];Array.Copy(utf,chars,1);
        char[] native="AB".ToCharArray();char[] copied=new char[2];Array.Copy(native,copied,2);
        if(chars[0]=='A' && copied[1]=='B' && ((object)native) is char[])checks|=128;
        return checks;
    }
}
