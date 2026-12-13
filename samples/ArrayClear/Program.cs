using System;
namespace NilFramework.Samples.ArrayClear;

public static class Program
{
    struct Reading {public long Value;public object? Sensor;}
    public static int Main()
    {
        var sensor=new object();
        var samples=new Reading[3];
        samples[0]=new Reading{Value=123,Sensor=sensor};
        samples[1]=new Reading{Value=456,Sensor=new object()};
        samples[2]=new Reading{Value=789,Sensor=sensor};
        Array.Clear(samples,1,1);
        GC.Collect();
        if(samples[0].Value!=123 || samples[0].Sensor!=sensor ||
           samples[1].Value!=0 || samples[1].Sensor!=null ||
           samples[2].Value!=789 || samples[2].Sensor!=sensor)return 1;
        Array.Clear(samples,0,samples.Length);
        GC.Collect();
        for(int i=0;i<samples.Length;i++)
            if(samples[i].Value!=0 || samples[i].Sensor!=null)return 2;
        return 255;
    }
}
