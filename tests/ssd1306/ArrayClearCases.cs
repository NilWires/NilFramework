using System;
namespace SsdTests;
public static class ArrayClearCases
{
    struct Item {public long Value;public object? Reference;}
    enum Code:ulong {Set=0xffffffffffffffffUL}
    static void Check(bool value){if(!value)throw new InvalidOperationException("Array.Clear contract");}
    static void Bad(Array? array,int index,int length,int expected)
    {
        int observed=0;
        try{Array.Clear(array!,index,length);}
        catch(ArgumentNullException){observed=1;}
        catch(IndexOutOfRangeException){observed=2;}
        Check(observed==expected);
    }
    public static int Run()
    {
        byte[] bytes={1,2,3,4};Array.Clear(bytes,1,2);
        Check(bytes[0]==1 && bytes[1]==0 && bytes[2]==0 && bytes[3]==4);
        Array.Clear(bytes,4,0);Array.Clear(new byte[0],0,0);
        Bad(null,-1,-1,1);Bad(bytes,-1,0,2);Bad(bytes,0,-1,2);
        Bad(bytes,5,0,2);Bad(bytes,3,2,2);Bad(bytes,int.MaxValue,int.MaxValue,2);
        Check(bytes[0]==1 && bytes[3]==4);
        long[] wide={long.MinValue,long.MaxValue,42};Array.Clear(wide,1,1);
        Check(wide[0]==long.MinValue && wide[1]==0 && wide[2]==42);
        double[] doubles={1.25,-2.5};Array.Clear(doubles,0,2);Check(doubles[0]==0 && doubles[1]==0);
        Code[] enums={Code.Set,Code.Set};Array.Clear(enums,1,1);Check(enums[0]==Code.Set && (ulong)enums[1]==0);
        var alive=new object();object?[] refs={alive,new object(),alive};Array view=refs;
        Array.Clear(view,1,1);GC.Collect();Check(refs[0]==alive && refs[1]==null && refs[2]==alive);
        Item[] items={new Item{Value=123,Reference=alive},new Item{Value=-456,Reference=new object()}};
        Array.Clear(items,1,1);GC.Collect();Check(items[0].Value==123 && items[0].Reference==alive && items[1].Value==0 && items[1].Reference==null);
        bool[] flags={true,true};Array.Clear(flags,0,1);Check(!flags[0] && flags[1]);
        return 255;
    }
}
