using System;
using System.Runtime.CompilerServices;
namespace NilFramework.Samples.GcCollection;
public sealed class Node {public int Value;public string Text="";public Node? Next;}
public struct Payload {public string Text;public long Value;}
public static class Program
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AllocateGarbage()
    {
        var bytes=new byte[256];bytes[255]=42;
        var text=new string('g',32);
        return bytes[255]+text.Length;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref Payload Select(Payload[] values)=>ref values[1];
    public static int Main()
    {
        var anchor=new Node{Value=42,Text=new string('ж',32)};anchor.Next=anchor;
        var values=new Payload[2];values[1]=new Payload{Text=anchor.Text,Value=1234567890123L};
        ref Payload alias=ref Select(values);
        int sum=0;
        for(int i=0;i<64;i++)
        {
            sum+=AllocateGarbage();
            GC.Collect();
            uint free=nanoFramework.Runtime.Native.GC.Run(false);
            if(free==0 || anchor.Next!=anchor || anchor.Value!=42 || anchor.Text[0]!='ж' ||
               alias.Text!=anchor.Text || alias.Value!=1234567890123L)return 0;
        }
        return sum==64*74 ? 255 : 0;
    }
}
