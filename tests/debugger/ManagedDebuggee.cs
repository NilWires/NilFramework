using System;
namespace NilFramework.Debugging;
public struct Position { public int X; public long Y; }
public class DebugNodeBase { public int Tag; }
public class DebugNode : DebugNodeBase { public int Value; public DebugNode? Next; public Position Location; }
public static class ManagedDebuggee
{
    private static int SharedCounter;
    private static DebugNode? SharedNode;
    public static int Entry(int left,int right)
    {
        Position point=new Position { X=left,Y=1234567890123L };
        DebugNode node=new DebugNode { Value=42,Tag=99,Location=point };
        node.Next=node;
        int[] samples=new int[] {left,right,left+right};
        Position[] points=new Position[2]; points[1]=point;
        string message="Привет, NilFramework!";
        double voltage=1.25;
        ulong counter=18446744073709551610UL;
        nint nativeSigned=-42; nuint nativeUnsigned=nuint.MaxValue;
        nint[] nativeWords=new nint[]{nativeSigned,7};
        DebugNodeBase root=node;
        DebugNode?[] references=new DebugNode?[] {node,null};
        ulong[] wide=new ulong[] {counter,counter-1};
        double[] reals=new double[] {voltage,voltage+1};
        string preview=new string('ж',300);
        SharedCounter=123; SharedNode=node;
        object boxedPoint=point; object boxedWide=counter;
        ref int alias=ref Select(samples); alias=right+10;
        ref Position pointAlias=ref points[1];
        int result=node.Value+samples[2]+point.X; // BREAK_MANAGED
        return result+(int)voltage+(int)(counter&1)+(message.Length>0 ? 0 : 1)+points[1].X-point.X+(nativeWords[0]==nativeSigned && nativeUnsigned==nuint.MaxValue?0:1);
    }
    private static ref int Select(int[] values) { return ref values[1]; }
    public static int Exceptions(int left,int right)
    {
        try { throw new InvalidOperationException("caught"); }
        catch(InvalidOperationException) { SharedCounter=1; }
        throw new ArgumentException("uncaught");
    }

    public static int Scopes(int left,int right)
    {
        int total=0;
        {
            int[] value=new int[] {left,right};
            total+=value[0]; // BREAK_SCOPE_ONE
        }
        {
            double[] value=new double[] {left,right};
            total+=(int)value[1]; // BREAK_SCOPE_TWO
        }
        return total; // BREAK_SCOPE_END
    }

}
