using System;
namespace NilFramework.Samples.RuntimeSmoke;
public struct Point { public int X; public long Y; }
public sealed class Node { public int Value; public Node? Next; }
public static class Program
{
    private static int Seed=7;
    private static int Add(int left,int right)
    {
        int total=left+right;
        return total;
    }
    public static int Main()
    {
        int checks=0;
        int[] numbers=new int[] {Seed,5,12};
        if(Add(numbers[0],numbers[1])==numbers[2]) checks|=1;
        string text="Hex"+"Anvil";
        if(text.Length==8 && text[3]=='A') checks|=2;
        Point point=new Point {X=Seed,Y=1234567890123L};
        ref int alias=ref numbers[1]; alias=9;
        if(alias==9 && point.Y==1234567890123L) checks|=4;
        object boxed=point; Point copy=(Point)boxed;
        if(copy.X==7 && copy.Y==point.Y) checks|=8;
        Node node=new Node {Value=13}; node.Next=node;
        if(node.Next.Value==13) checks|=16;
        double voltage=1.25; ulong wide=18446744073709551610UL;
        if(voltage*2==2.5 && wide-1==18446744073709551609UL) checks|=32;
        try { throw new InvalidOperationException("smoke"); }
        catch(InvalidOperationException e) { if(e.Message=="smoke") checks|=64; }
        finally { checks|=128; }
        return checks;
    }
}
