using System;
namespace RandomTests;
public static class Cases
{
    private static uint Fold(uint hash,uint value)=>unchecked((hash^value)*16777619U);
    public static int Streams()
    {
        uint hash=2166136261;
        int[] seeds={0,1,-1,int.MinValue,int.MaxValue,123456789};
        foreach(int seed in seeds)
        {
            var random=new Random(seed);
            for(int i=0;i<80;i++)
            {
                hash=Fold(hash,(uint)random.Next());
                hash=Fold(hash,(uint)random.Next(i%2==0?100:int.MaxValue));
                hash=Fold(hash,unchecked((uint)random.Next(int.MinValue,int.MaxValue)));
                hash=Fold(hash,unchecked((uint)random.Next(-200,17)));
                long bits=BitConverter.DoubleToInt64Bits(random.NextDouble());
                hash=Fold(hash,unchecked((uint)bits));hash=Fold(hash,unchecked((uint)(bits>>32)));
                byte[] data=new byte[i%35];random.NextBytes(data);
                foreach(byte value in data)hash=Fold(hash,value);
                GC.Collect();
            }
        }
        return unchecked((int)hash);
    }
    private sealed class Half:Random {public Half():base(12){}protected override double Sample()=>0.5;}
    public static int Contracts()
    {
        var random=new Random(42);var untouched=new Random(42);int errors=0;
        try{random.Next(-1);}catch(ArgumentOutOfRangeException){errors++;}
        try{random.Next(3,2);}catch(ArgumentOutOfRangeException){errors++;}
        try{random.NextBytes(null);}catch(ArgumentNullException){errors++;}
        if(errors!=3 || random.Next()!=untouched.Next())return 1;
        for(int i=0;i<50;i++)if(random.Next(0)!=0||random.Next(5,5)!=5)return 2;
        var half=new Half();if(half.NextDouble()!=0.5||half.Next(100)!=50||half.Next(-20,20)!=0)return 3;
        byte[] data=new byte[257];random.NextBytes(data);GC.Collect();
        int different=0;for(int i=1;i<data.Length;i++)if(data[i]!=data[0])different++;
        return different>200?255:4;
    }
    public static int DefaultContracts()
    {
        var left=new Random();var right=new Random();bool differs=false;
        for(int i=0;i<20;i++)
        {
            if(left.Next()!=right.Next())differs=true;
            int value=left.Next(100);double fraction=right.NextDouble();
            if(value<0||value>=100||fraction<0||fraction>=1)return 1;
        }
        return differs?255:2;
    }
    public static int SmallText()
    {
        byte[] a={0,255};sbyte[] b={0,-128,127};short[] c={-32768,32767};ushort[] d={0,65535};uint[] e={0,uint.MaxValue};
        return a[1].ToString()=="255"&&b[1].ToString()=="-128"&&b[2].ToString()=="127"&&c[0].ToString()=="-32768"&&c[1].ToString()=="32767"&&d[1].ToString()=="65535"&&e[1].ToString()=="4294967295"?255:1;
    }
}
