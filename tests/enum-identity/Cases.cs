using System;
using System.Collections.Generic;
namespace EnumIdentity;
public enum First { One=1 }
public enum Second { One=1 }
public enum Signed : sbyte { Minus=-1 }
public enum Wide : ulong { Max=ulong.MaxValue }
public enum S8:sbyte { High=-128,Missing=2 }
public enum U8:byte { High=128,Missing=2 }
public enum S16:short { High=-32768,Missing=2 }
public enum U16:ushort { High=32768,Missing=2 }
public enum S32:int { High=int.MinValue,Missing=2 }
public enum U32:uint { High=0x80000000,Missing=2 }
public enum S64:long { High=long.MinValue,Missing=2 }
public enum U64:ulong { High=0x8000000000000000UL,Missing=2 }
public static class Cases
{
    private static object Box<T>(T value)=>value!;
    private static T Identity<T>(T value)=>value;
    private static bool Flag<T>(T value,Enum flag) where T:Enum=>value.HasFlag(flag);
    private static bool RefFlag<T>(ref T value,Enum flag) where T:Enum=>value.HasFlag(flag);
    private static bool Flags()
    {
        Enum[] values={S8.High,U8.High,S16.High,U16.High,S32.High,U32.High,S64.High,U64.High};
        Enum[] zero={(S8)0,(U8)0,(S16)0,(U16)0,(S32)0,(U32)0,(S64)0,(U64)0};
        Enum[] missing={S8.Missing,U8.Missing,S16.Missing,U16.Missing,S32.Missing,U32.Missing,S64.Missing,U64.Missing};
        for(int i=0;i<values.Length;i++){
            if(!values[i].HasFlag(values[i]) || !values[i].HasFlag(zero[i]) || values[i].HasFlag(missing[i]))return false;
            GC.Collect();
        }
        if(!Flag(S8.High,S8.High) || !Flag(U64.High,(U64)0))return false;
        S8[] packed={S8.High,S8.Missing};U16[] words={U16.High,U16.Missing};
        if(!RefFlag(ref packed[0],S8.High) || !RefFlag(ref words[0],U16.High))return false;
        int errors=0;
        try{First.One.HasFlag(Second.One);}catch(ArgumentException){errors++;}
        try{First.One.HasFlag(null!);}catch(ArgumentNullException){errors++;}
        Enum nil=null;try{nil.HasFlag(First.One);}catch(NullReferenceException){errors++;}
        return errors==3;
    }
    public static int Run()
    {
        if(!Flags())return -100;
        int bits=0;object first=First.One;object second=Second.One;object integer=1;
        if(first is First && first is not Second && first is not int)bits|=1;
        if(first.Equals(First.One) && !first.Equals(second) && !first.Equals(integer))bits|=2;
        if((int)first==1)bits|=4;
        if((Second)first==Second.One)bits|=8;
        if((First)first==First.One)bits|=16;
        if(Box<First>(Identity(First.One)) is First && Box<Second>(Identity(Second.One)) is Second)bits|=32;
        Signed[] small={Signed.Minus};Wide[] wide={Wide.Max};
        bool wrongWidth=false;try {long invalid=(long)first;} catch(InvalidCastException){wrongWidth=true;}
        if(wrongWidth && (int)small[0]==-1 && (ulong)wide[0]==ulong.MaxValue && Box(wide[0]) is Wide && Box(wide[0]) is not ulong && (ulong)Box(wide[0])==ulong.MaxValue)bits|=64;
        var map=new Dictionary<First,string>();map.Add(First.One,"enum");
        if(map[First.One]=="enum" && first.GetHashCode()==1)bits|=128;
        return bits;
    }
}
