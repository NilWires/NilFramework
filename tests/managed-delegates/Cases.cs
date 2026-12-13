using System;
using System.Collections.Generic;
namespace ManagedDelegates;
public static class Cases
{
    private class Animal {public int Value;}
    private sealed class Dog:Animal{}
    private struct Record {public string Text;public int Value;}
    private delegate TResult Transform<in T,out TResult>(T value);
    private delegate T Identity<T>(T value);
    private sealed class Receiver {public int Value;public int Add(int n)=>Value+n;public void Put(Animal value){Value=value.Value;}}
    private static T Echo<T>(T value)=>value;
    private static Dog MakeDog()=>new Dog{Value=23};
    private static int Increment(int n)=>n+1;
    private interface IReader{int Read();}
    private class Reader:IReader{public virtual int Read()=>3;public virtual T Echo<T>(T value)=>value;}
    private sealed class DerivedReader:Reader{public override int Read()=>17;public override T Echo<T>(T value)=>value;}
    private struct Counter:IReader{public int Value;public int Read()=>++Value;}
    private static Reader? NullReader()=>null;
    public static int VirtualMethods()
    {
        int checks=0;var derived=new DerivedReader();Reader reader=derived;Func<int> throughBase=reader.Read;if(throughBase()==17)checks|=1;
        Func<int> throughDerived=derived.Read;if(throughBase==throughDerived && object.Equals(throughBase,throughDerived))checks|=2;
        IReader contract=derived;Func<int> throughInterface=contract.Read;if(throughInterface()==17 && throughInterface==throughDerived)checks|=4;
        IReader boxed=new Counter();Func<int> mutate=boxed.Read;if(mutate()==1 && mutate()==2)checks|=8;
        var value=new Counter();Func<int> copy=value.Read;if(copy()==1 && copy()==2 && value.Value==0)checks|=16;
        Func<string,string> generic=reader.Echo<string>;if(generic("generic")=="generic")checks|=32;
        Reader? absent=NullReader();try{Func<int> missing=absent!.Read;_=missing();}catch(NullReferenceException){checks|=64;}
        if(throughInterface.GetHashCode()==throughDerived.GetHashCode())checks|=128;
        return checks;
    }
    public static int Additional()
    {
        int checks=0,seen=0;EventHandler<Dog> handler=(sender,dog)=>{if(sender is Receiver)seen=dog.Value;};handler(new Receiver(),new Dog{Value=13});if(seen==13)checks|=1;
        Func<bool,bool> negate=value=>!value;if(!negate(true) && negate(false))checks|=2;
        Func<Func<int>> nested=()=>()=>17;if(nested()()==17)checks|=4;
        Action<string,string,string,string> four=(a,b,c,d)=>{if(a+b+c+d=="abcd")seen++;};four("a","b","c","d");if(seen==14)checks|=8;
        Func<int,int>? absent=null;try{absent!(1);}catch(NullReferenceException){checks|=16;}
        try{Comparer<int>.Create(null!);}catch(ArgumentNullException){checks|=32;}
        var empty=new List<int>();try{empty.FindAll(null!);}catch(ArgumentNullException){checks|=64;}
        if(empty.TrueForAll(n=>false) && !empty.Exists(n=>true))checks|=128;
        return checks;
    }
    public static int Equality()
    {
        int checks=0;Func<int,int> first=new Func<int,int>(Increment),second=new Func<int,int>(Increment);
        if(first==second && !object.ReferenceEquals(first,second))checks|=1;
        if(object.Equals(first,second) && first.Equals(second))checks|=2;
        if(first.GetHashCode()==second.GetHashCode())checks|=4;
        var map=new Dictionary<Func<int,int>,int>();map[first]=7;if(map[second]==7)checks|=8;
        var a=new Receiver{Value=3};var b=new Receiver{Value=3};Func<int,int> x=a.Add,y=a.Add,z=b.Add;
        if(object.Equals(x,y) && !object.Equals(x,z) && x.GetHashCode()==y.GetHashCode())checks|=16;
        Func<int,int> left=first+x,right=second+y;if(object.Equals(left,right) && left.GetHashCode()==right.GetHashCode())checks|=32;
        Func<int,int> reverse=x+first;if(!object.Equals(left,reverse))checks|=64;
        if(!object.Equals(first,"other") && !object.Equals(first,null))checks|=128;
        return checks;
    }
    public static int Basic()
    {
        int checks=0,sum=0;Action<int> action=n=>sum+=n;action(7);if(sum==7)checks|=1;
        Func<int,int> add=n=>n+3;if(add(9)==12)checks|=2;
        Func<string?,string?> nullable=s=>s==null?null:s+"!";if(nullable(null)==null && nullable("a")=="a!")checks|=4;
        Func<Record,Record> transform=r=>new Record{Text=r.Text+"+",Value=r.Value+1};var record=transform(new Record{Text="kept",Value=8});if(record.Text=="kept+" && record.Value==9)checks|=8;
        Func<string,int,string,int,string> four=(a,b,c,d)=>a+b+c+d;if(four("x",3,"y",4)=="x3y4")checks|=16;
        var receiver=new Receiver{Value=11};Func<int,int> instance=receiver.Add;if(instance(2)==13)checks|=32;
        Identity<Record> identity=Echo<Record>;if(identity(record).Text=="kept+")checks|=64;
        for(int i=0;i<120;i++)record=transform(record);if(record.Value==129 && record.Text.Length==125)checks|=128;
        return checks;
    }
    public static int Multicast()
    {
        int checks=0,order=0;Func<int,int> first=n=>{order=order*10+1;return n+1;};Func<int,int> second=n=>{order=order*10+2;return n+2;};
        var combined=first+second;if(combined(5)==7 && order==12)checks|=1;
        combined-=second;order=0;if(combined!(3)==4 && order==1)checks|=2;
        if(first==combined && first!=second)checks|=4;
        Func<int,int> broken=n=>throw new ApplicationException("delegate");combined=first+broken+second;order=0;
        try{combined(0);}catch(ApplicationException e){if(order==1 && e.Message=="delegate")checks|=8;}
        Func<Record> a=()=>new Record{Text="first",Value=1};Func<Record> b=()=>new Record{Text="last",Value=2};Func<Record> records=a+b;if(records().Text=="last")checks|=16;
        Func<Dog> dog=MakeDog;Func<Animal> widened=dog;Func<Animal> animal=()=>new Animal();
        try{_=widened+animal;}catch(ArgumentException){checks|=32;}
        Func<int,int>? empty=first;empty-=first;if(empty==null)checks|=64;
        Func<string?> nullResult=()=>null;if(nullResult()==null)checks|=128;
        return checks;
    }
    public static int Variance()
    {
        int checks=0;Func<Dog> dogs=MakeDog;Func<Animal> animals=dogs;if(animals().Value==23)checks|=1;
        var receiver=new Receiver();Action<Animal> put=receiver.Put;Action<Dog> narrow=put;narrow(new Dog{Value=31});if(receiver.Value==31)checks|=2;
        Transform<Animal,Dog> original=a=>new Dog{Value=a.Value+1};Transform<Dog,Animal> changed=original;if(changed(new Dog{Value=5}).Value==6)checks|=4;
        object value=original;if(value is Transform<Dog,Animal> && value is not Transform<string,Animal>)checks|=8;
        Func<Animal> group=MakeDog;if(group().Value==23)checks|=16;
        Action<Dog> contravariantGroup=receiver.Put;contravariantGroup(new Dog{Value=41});if(receiver.Value==41)checks|=32;
        Func<Animal>[] storage=new Func<Animal>[1];storage[0]=dogs;if(storage[0]().Value==23)checks|=64;
        object integer=(Func<int>)(()=>3);if(integer is not Func<object>)checks|=128;
        return checks;
    }
    public static int Collections()
    {
        int checks=0;var list=new List<int>(new[]{7,1,4});int direction=-1;list.Sort((a,b)=>(a-b)*direction);if(list[0]==7 && list[2]==1)checks|=1;
        string[] texts=new[]{"long","a","bb"};Array.Sort(texts,(a,b)=>a.Length-b.Length);if(texts[0]=="a" && texts[2]=="long")checks|=2;
        var records=new List<Record>(new[]{new Record{Text="b",Value=2},new Record{Text="a",Value=1}});records.Sort((a,b)=>a.Value-b.Value);if(records[0].Text=="a")checks|=4;
        var comparer=Comparer<int>.Create((a,b)=>a-b);if(comparer.Compare(1,3)<0)checks|=8;
        var matches=list.FindAll(n=>n>2);if(matches.Count==2 && list.Exists(n=>n==4) && list.FindIndex(n=>n==1)==2 && list.Find(n=>n==4)==4 && list.TrueForAll(n=>n>0))checks|=16;
        var converted=list.ConvertAll(n=>"v"+n);int sum=0;list.ForEach(n=>sum+=n);if(converted[1]=="v4" && sum==12)checks|=32;
        try{list.ForEach(n=>list.Add(n));}catch(InvalidOperationException){checks|=64;}
        try{Array.Sort(texts,(a,b)=>throw new ApplicationException("compare"));}catch(InvalidOperationException e){if(e.InnerException is ApplicationException)checks|=128;}
        return checks;
    }
}
