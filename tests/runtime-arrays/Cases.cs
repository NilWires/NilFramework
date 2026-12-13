using System;
using System.Collections;
namespace RuntimeArrayTests;
public interface IValue { int Read(); }
public sealed class Value : IValue { public int Number; public int Read()=>Number; }
public struct Pair { public int Number; public string Text; }
public enum Mode : byte { On=7 }
public static class Cases
{
    public static int Run()
    {
        if(System.Threading.Timeout.InfiniteTimeSpan.Ticks!=-10000 || System.Threading.Timeout.Infinite!=-1)return -10;
#if !DESKTOP_ORACLE
        var socketError=new System.Net.Sockets.SocketException(System.Net.Sockets.SocketError.TimedOut);
        if(socketError.ErrorCode!=(int)System.Net.Sockets.SocketError.TimedOut)return -11;
        try{throw new ObjectDisposedException();}catch(ObjectDisposedException e){if(e.Message.Length==0)return -12;}
#endif
        int bits=0;
        var strings=new ArrayList();strings.Add("hello");strings.Add(null);
        var text=(string[])strings.ToArray(typeof(string));GC.Collect();
        if(text.Length==2 && text[0]=="hello" && text[1]==null)bits|=1;
        var ints=new ArrayList();ints.Add(42);ints.Add(-7);
        var numbers=(int[])ints.ToArray(typeof(int));
        if(numbers[0]==42 && numbers[1]==-7)bits|=2;
        var pairs=new ArrayList();pairs.Add(new Pair{Number=9,Text="rooted"});
        var aggregate=(Pair[])pairs.ToArray(typeof(Pair));pairs.Clear();GC.Collect();
        if(aggregate[0].Number==9 && aggregate[0].Text=="rooted")bits|=4;
        var values=new ArrayList();values.Add(new Value{Number=13});
        var interfaces=(IValue[])values.ToArray(typeof(IValue));
        if(interfaces[0].Read()==13)bits|=8;
        var modes=new ArrayList();modes.Add(Mode.On);
        if(((Mode[])modes.ToArray(typeof(Mode)))[0]==Mode.On)bits|=16;
        var optional=new ArrayList();optional.Add(null);optional.Add(5);
        var nullable=(int?[])optional.ToArray(typeof(int?));
        if(!nullable[0].HasValue && nullable[1].Value==5)bits|=32;
        var nested=new ArrayList();nested.Add(numbers);
        if(((int[][])nested.ToArray(typeof(int[])))[0][1]==-7)bits|=64;
        int errors=0;
        try{strings.ToArray(null!);}catch(ArgumentNullException){errors++;}
        try{strings.ToArray(typeof(void));}catch(NotSupportedException){errors++;}
        try{strings.ToArray(typeof(int));}catch(InvalidCastException){errors++;}
        var dynamicArray=Array.CreateInstance(typeof(Pair),1);
        dynamicArray.SetValue(new Pair{Number=11,Text="dynamic"},0);GC.Collect();
        object sample=new Value{Number=17};
        var discovered=Array.CreateInstance(sample.GetType(),1);discovered.SetValue(sample,0);
        if(errors==3 && new ArrayList().ToArray(typeof(string)).Length==0 && ((Pair)dynamicArray.GetValue(0)).Text=="dynamic" && ((Value)discovered.GetValue(0)).Number==17 && dynamicArray.GetType()==typeof(Pair[]))bits|=128;
        return bits;
    }
}
