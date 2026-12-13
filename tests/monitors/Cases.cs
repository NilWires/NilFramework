using System;
using System.Threading;
namespace MonitorTests;
public sealed class IdentityOnly
{
    public override bool Equals(object other)=>throw new InvalidOperationException("Monitor called Equals.");
    public override int GetHashCode()=>throw new InvalidOperationException("Monitor called GetHashCode.");
}
public static class Cases
{
    private static void Reenter(object obj,int remaining){lock(obj){GC.Collect();if(remaining>0)Reenter(obj,remaining-1);if(!Monitor.IsEntered(obj))throw new Exception();}}
    public static int Syntax()
    {
        int bits=0;object first=new IdentityOnly(),second=new IdentityOnly();
        lock(first){if(Monitor.IsEntered(first))bits|=1;lock(first){if(Monitor.IsEntered(first))bits|=2;}if(Monitor.IsEntered(first))bits|=4;lock(second){if(Monitor.IsEntered(second) && Monitor.IsEntered(first))bits|=8;}if(!Monitor.IsEntered(second))bits|=16;}
        if(!Monitor.IsEntered(first))bits|=32;
        try{lock(first){GC.Collect();throw new InvalidOperationException("body");}}catch(InvalidOperationException){if(!Monitor.IsEntered(first))bits|=64;}
        Reenter(first,8);if(!Monitor.IsEntered(first))bits|=128;return bits;
    }
    public static int Errors()
    {
        int bits=0;object obj=new object();
        try{Monitor.Enter(null);}catch(ArgumentNullException){bits|=1;}
        try{Monitor.Exit(null);}catch(ArgumentNullException){bits|=2;}
        try{Monitor.IsEntered(null);}catch(ArgumentNullException){bits|=4;}
        try{Monitor.Exit(obj);}catch(SynchronizationLockException){bits|=8;}
        bool taken=true;try{Monitor.Enter(obj,ref taken);}catch(ArgumentException){if(taken && !Monitor.IsEntered(obj))bits|=16;}
        taken=false;try{Monitor.Enter(null,ref taken);}catch(ArgumentNullException){if(!taken)bits|=32;}
        Monitor.Enter(obj,ref taken);if(taken && Monitor.IsEntered(obj))bits|=64;Monitor.Exit(obj);
        try{Monitor.Exit(obj);}catch(SynchronizationLockException){bits|=128;}
        return bits;
    }
    public static int Capacity()
    {
        var objects=new object[33];for(int i=0;i<objects.Length;i++)objects[i]=new IdentityOnly();
        int held=0;bool taken=false;
        try{
            for(;held<32;held++)Monitor.Enter(objects[held]);GC.Collect();
            try{Monitor.Enter(objects[32],ref taken);return 1;}catch(InvalidOperationException){if(taken || Monitor.IsEntered(objects[32]))return 2;}
            Monitor.Enter(objects[0]);Monitor.Exit(objects[0]);if(!Monitor.IsEntered(objects[0]))return 3;
            for(int i=0;i<32;i++)if(!Monitor.IsEntered(objects[i]))return 4;
        }finally{for(int i=0;i<held;i++)Monitor.Exit(objects[i]);}
        for(int i=0;i<objects.Length;i++)if(Monitor.IsEntered(objects[i]))return 5;
        for(int cycle=0;cycle<3;cycle++){for(int i=0;i<32;i++)Monitor.Enter(objects[i]);GC.Collect();for(int i=31;i>=0;i--)Monitor.Exit(objects[i]);}
        Monitor.Enter(objects[32],ref taken);if(!taken)return 6;Monitor.Exit(objects[32]);return 255;
    }
}
