using System;
using System.Collections;
using System.Collections.Generic;
namespace FrameworkBacklog;
public static class Cases
{
    public static int SearchValues()
    {
        int flags=0;var list=new List<int>(new[]{1,2,1,3,1});
        if(list.LastIndexOf(1)==4 && list.LastIndexOf(1,3)==2)flags|=1;
        if(list.LastIndexOf(1,3,2)==2 && list.LastIndexOf(9)==-1 && list.LastIndexOf(1,2,0)==-1)flags|=2;
        var nullable=new List<int?>(new int?[]{null,7,null});if(nullable.LastIndexOf(null)==2 && nullable.LastIndexOf(7)==1)flags|=4;
        var numbers=new List<double>(new[]{double.NaN,1,double.NaN});if(numbers.LastIndexOf(double.NaN)==2 && numbers.LastIndexOf(1)==1)flags|=8;
        var values=new List<Key>(new[]{new Key{Value=1},new Key{Value=2},new Key{Value=1}});if(values.LastIndexOf(new Key{Value=1})==2)flags|=16;
        var array=new ArrayList(new object?[]{"x",null,"x",null});if(array.LastIndexOf("x")==2 && array.LastIndexOf(null)==3 && array.LastIndexOf("x",1)==0)flags|=32;
        var iterator=list.GetEnumerator();iterator.MoveNext();list.LastIndexOf(1);if(iterator.MoveNext() && iterator.Current==2)flags|=64;
        var text=new List<string?>(new string?[]{"x",null,"x"});if(text.LastIndexOf("x",1,2)==0 && text.LastIndexOf(null)==1)flags|=128;
        return flags;
    }
    public static int SearchRanges()
    {
        int hash=17;int[] indexes={int.MinValue,-2,-1,0,2,3,int.MaxValue};int[] counts={int.MinValue,-1,0,1,4,int.MaxValue};
        for(int size=0;size<=3;size+=3){
            var list=new List<int>();var array=new ArrayList();for(int i=0;i<size;i++){list.Add(i);array.Add(i);}
            for(int mode=0;mode<3;mode++)for(int i=0;i<indexes.Length;i++)for(int j=0;j<counts.Length;j++){
                int result;
                try{result=mode==0?list.LastIndexOf(1):mode==1?list.LastIndexOf(1,indexes[i]):list.LastIndexOf(1,indexes[i],counts[j]);}
                catch(ArgumentOutOfRangeException e){result=e.ParamName=="index"?11:e.ParamName=="count"?12:99;}
                hash=unchecked(hash*31+result);
                try{result=mode==0?array.LastIndexOf(1):mode==1?array.LastIndexOf(1,indexes[i]):array.LastIndexOf(1,indexes[i],counts[j]);}
                catch(ArgumentOutOfRangeException e){result=e.ParamName=="startIndex"?11:e.ParamName=="count"?12:99;}
                hash=unchecked(hash*31+result);
            }
        }
        return hash;
    }
    public static int PairSort()
    {
        int checks=0;int[] keys=new[]{3,1,2};string[] items=new[]{"three","one","two"};Array.Sort(keys,items);
        if(keys[0]==1 && items[0]=="one" && items[2]=="three")checks|=1;
        keys=new[]{99,3,1,2,88};items=new[]{"left","three","one","two","right"};Array.Sort(keys,items,1,3);
        if(keys[0]==99 && items[0]=="left" && items[1]=="one" && items[4]=="right")checks|=2;
#if NILFRAMEWORK_BACKLOG_SOURCE
        NilFramework.CompilerServices.ArrayPairAlgorithms<int,string>.Sort(keys,null,1,3,Comparer<int>.Create((a,b)=>b-a));
#else
        Array.Sort(keys,(string[]?)null,1,3,Comparer<int>.Create((a,b)=>b-a));
#endif
        if(keys[1]==3 && keys[3]==1)checks|=4;
        ulong[] wide=new[]{ulong.MaxValue,0UL,1UL};var values=new Key?[]{new Key{Value=9},null,new Key{Value=1}};Array.Sort(wide,values);
        if(!values[0].HasValue && values[2]!.Value.Value==9)checks|=8;
        int[] duplicate=new[]{2,1,2,1};int[] paired=new[]{20,10,20,10};Array.Sort(duplicate,paired);bool valid=true;for(int i=0;i<4;i++)if(paired[i]!=duplicate[i]*10)valid=false;if(valid)checks|=16;
        try{Array.Sort(new[]{2,1},new string[1]);}catch(ArgumentException){checks|=32;}
        try{
#if NILFRAMEWORK_BACKLOG_SOURCE
            NilFramework.CompilerServices.ArrayPairAlgorithms<int,string>.Sort(new[]{2,1},new[]{"two","one"},new Broken());
#else
            Array.Sort(new[]{2,1},new[]{"two","one"},new Broken());
#endif
        }catch(InvalidOperationException e){if(e.InnerException is ApplicationException)checks|=64;}
        var range=new[]{9,3,1,2,8};Array.Sort(range,1,3);if(Array.BinarySearch(range,1,3,2)==2 && range[0]==9 && range[4]==8)checks|=128;
        return checks;
    }
    public static int PredicateRanges()
    {
        int checks=0;var list=new List<int>(new[]{1,2,3,4,5,6});
        if(list.FindIndex(2,3,n=>n%2==0)==3 && list.FindLastIndex(4,3,n=>n%2==0)==3 && list.FindLast(n=>n%2==0)==6)checks|=1;
        var empty=new List<int>();if(empty.FindLastIndex(n=>true)==-1 && empty.FindIndex(0,0,n=>true)==-1 && empty.FindLastIndex(-1,0,n=>true)==-1)checks|=2;
        var iterator=list.GetEnumerator();if(list.RemoveAll(n=>false)==0 && iterator.MoveNext())checks|=4;
        int calls=0;int removed=list.RemoveAll(n=>{calls++;return n%2==0;});try{iterator.MoveNext();}catch(InvalidOperationException){if(calls==6 && removed==3 && list.Count==3 && list[2]==5)checks|=8;}
        int[] array=new[]{1,2,3,4,5,6};calls=0;var matches=Array.FindAll(array,n=>{calls++;return n>3;});if(calls==6 && matches.Length==3 && matches[0]==4 && Array.Find(array,n=>n==2)==2 && Array.FindLast(array,n=>n%2==0)==6)checks|=16;
        int sum=0;Array.ForEach(array,n=>sum+=n);var mapped=Array.ConvertAll(array,n=>"v"+n);if(sum==21 && mapped[5]=="v6" && Array.TrueForAll(array,n=>n>0) && Array.Exists(array,n=>n==3))checks|=32;
        if(Array.FindIndex(array,2,3,n=>n%2==0)==3 && Array.FindLastIndex(array,4,3,n=>n%2==0)==3 && Array.FindLastIndex(new int[0],n=>true)==-1)checks|=64;
        int errors=0;try{list.FindIndex(-1,n=>true);}catch(ArgumentOutOfRangeException){errors++;}try{list.FindLastIndex(1,3,n=>true);}catch(ArgumentOutOfRangeException){errors++;}try{Array.FindIndex<int>(null!,n=>true);}catch(ArgumentNullException){errors++;}try{Array.FindLastIndex(array,4,6,n=>true);}catch(ArgumentOutOfRangeException){errors++;}if(errors==4)checks|=128;
        return checks;
    }
    public static int TableSemantics()
    {
        int checks=0;var table=new Hashtable();table["a"]=1;var iterator=table.GetEnumerator();iterator.MoveNext();table["a"]=2;
        if((int)iterator.Value! ==1)checks|=1;
        try{iterator.Reset();}catch(InvalidOperationException){checks|=2;}
        table=new Hashtable();iterator=table.GetEnumerator();table.Clear();if(!iterator.MoveNext())checks|=4;
        table["a"]=1;iterator=table.GetEnumerator();table.Remove("missing");if(iterator.MoveNext())checks|=8;
        var keys=table.Keys;var values=table.Values;table["b"]=2;if(keys.Count==2 && values.Count==2)checks|=16;
        iterator=table.GetEnumerator();iterator.MoveNext();object key=iterator.Key;table.Clear();if(object.Equals(iterator.Key,key))checks|=32;
        try{iterator.MoveNext();}catch(InvalidOperationException){checks|=64;}
        table["a"]=1;iterator=table.GetEnumerator();iterator.MoveNext();iterator.MoveNext();try{_=iterator.Value;}catch(InvalidOperationException){checks|=128;}
        return checks;
    }
    private readonly struct Immutable {public readonly int Value;public Immutable(int value){Value=value;}public int Read()=>Value;}
    private struct Mutable {public int Value;public int Bump(){Value++;return Value;}public override string ToString(){Value++;return Value.ToString();}}
    private static ref readonly object Head(object[] array)=>ref array[0];
    private static int InRead(in Immutable value)=>value.Read();
    private static int InMutation(in Mutable value)=>value.Bump();
    private static string FirstText<T>(T[] array)=>array[0]!.ToString()!;
    private static string InText<T>(in T value)=>value!.ToString()!;
    private static int GenericHash<T>(ref T value)=>value!.GetHashCode();
    private static bool GenericEquals<T>(ref T value,object? other)=>value!.Equals(other);
    private sealed class Plain{}
    private struct OverrideHash {public override int GetHashCode()=>-7;}
    private interface ISource<out T>{T Get();}
    private interface ISink<in T>{void Put(T value);}
    private class Animal {public int Value;}
    private sealed class Dog:Animal{}
    private sealed class Source:ISource<Dog>{public Dog Get()=>new Dog{Value=17};}
    private sealed class Sink:ISink<Animal>{public int Seen;public void Put(Animal value){Seen=value.Value;}}
    private sealed class AnimalComparer:IComparer<Animal>{public int Compare(Animal? a,Animal? b)=>a!.Value-b!.Value;}
    private sealed class Explicit:ISource<Dog>{Dog ISource<Dog>.Get()=>new Dog{Value=23};}
    private class BaseSource:ISource<Animal>{Animal ISource<Animal>.Get()=>new Animal{Value=31};}
    private sealed class ExactWins:BaseSource,ISource<Dog>{Dog ISource<Dog>.Get()=>new Dog{Value=47};}
    public static int Variance()
    {
        int checks=0;ISource<Dog> source=new Source();ISource<Animal> widened=source;
        if(widened.Get().Value==17)checks|=1;
        var sink=new Sink();ISink<Dog> narrow=sink;narrow.Put(new Dog{Value=19});if(sink.Seen==19)checks|=2;
        IComparer<Dog> comparer=new AnimalComparer();var dogs=new List<Dog>(new[]{new Dog{Value=8},new Dog{Value=2}});dogs.Sort(comparer);if(dogs[0].Value==2)checks|=4;
        ISource<Animal> explicitSource=new Explicit();if(explicitSource.Get().Value==23)checks|=8;
        IEnumerable<Dog> sequence=dogs;IEnumerable<Animal> animals=sequence;int sum=0;foreach(Animal animal in animals)sum+=animal.Value;if(sum==10)checks|=16;
        object boxed=source;if(boxed is ISource<Animal> && !(boxed is ISource<string>))checks|=32;
        ISource<Animal> exact=new ExactWins();if(exact.Get().Value==47)checks|=64;
        if(((object)new List<int>()) is not IEnumerable<object>)checks|=128;
        return checks;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Same(int value)=>value;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static long Same(long value)=>value;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static nint SameNative(nint value)=>value;
    // Audit B5: every lowering below emits a negative minimum constant. The
    // generated IR must not depend on the culture of the compiling host.
    public static int CultureNumerics()
    {
        int checks=0;
        if(Same(-7)/Same(2)==-3 && Same(-7)%Same(2)==-1)checks|=1;
        try{int ignored=Same(int.MinValue)/Same(-1);}catch(OverflowException){checks|=2;}
        try{long ignored=Same(long.MinValue)/Same(-1L);}catch(OverflowException){checks|=4;}
        try{short ignored=checked((short)Same(-40000));}catch(OverflowException){checks|=8;}
        if(checked((sbyte)Same(-128))==-128 && checked((int)Same(-2147483648L))==int.MinValue)checks|=16;
        try{int ignored=Math.Abs(Same(int.MinValue));}catch(OverflowException){checks|=32;}
        if(Math.Abs(Same(-5))==5 && nint.MinValue<0 && checked((int)SameNative(-9))==-9)checks|=64;
        return checks==127 ? 255 : checks;
    }
    private struct Labeled {public string Name;public int Value;}
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static Labeled? MakeLabeled(int value)=>value<0 ? null : new Labeled{Name="n"+value.ToString(),Value=value};
    // Audit B6: the Nullable payload lives only on the evaluation stack while
    // its box is allocated; a collection there must not free the payload's references.
    public static int NullableBoxing()
    {
        for(int i=0;i<8;i++) {
            object? boxed=MakeLabeled(i);
            if(boxed==null)return 1;
            var value=(Labeled)boxed;
            if(value.Value!=i || value.Name!="n"+i.ToString())return 2;
        }
        object? empty=MakeLabeled(-1);
        return empty==null ? 255 : 3;
    }
    private static bool SameValue<T>(T left,T right)=>left!.Equals(right);
    private static string BooleanGeneric<T>(T value)=>value!.ToString()!;
    public static int BooleanFormatting(){
        bool yes=true,no=false;var values=new[]{false,true};
        if(yes.ToString()!="True" || no.ToString()!="False")return 1;
        if(values[0].ToString()!="False" || values[1].ToString()!="True")return 2;
        if(BooleanGeneric(yes)!="True" || BooleanGeneric(no)!="False")return 3;
        return 255;
    }
    public static int ConstrainedObjects()
    {
        if(SameValue(1,2) || !SameValue(3,3))return 0;
        if(SameValue(new Mutable{Value=1},new Mutable{Value=2}) || !SameValue(new Mutable{Value=3},new Mutable{Value=3}))return 0;
        int checks=0;string[] strings=new[]{"text"};if(FirstText(strings)=="text")checks|=1;
        int[] integers=new[]{-13};if(FirstText(integers)=="-13")checks|=2;
        if(GenericTextProbe()==41)checks|=4;
        var value=new Mutable{Value=3};if(InText(in value)=="4" && value.Value==3)checks|=8;
        int number=-17;if(GenericHash(ref number)==-17 && GenericEquals(ref number,(object)(-17)) && !GenericEquals(ref number,(object)17))checks|=16;
        var custom=new OverrideHash();if(GenericHash(ref custom)==-7)checks|=32;
        var plain=new[]{new Plain()};if(FirstText(plain)=="FrameworkBacklog.Cases+Plain")checks|=64;
        string? absent=null;try{_=GenericHash(ref absent);}catch(NullReferenceException){checks|=128;}
        return checks;
    }
    public static int GenericTextProbe(){var values=new[]{new Mutable{Value=3}};string text=FirstText(values);return values[0].Value*10+(text=="4"?1:0);}
    public static int ReadOnlyRefs()
    {
        int checks=0;var value=new Immutable(17);if(InRead(in value)==17)checks|=1;
        var mutable=new Mutable{Value=3};if(InMutation(in mutable)==4 && mutable.Value==3)checks|=2;
        string[] strings=new[]{"read"};object[] view=strings;ref readonly object head=ref Head(view);if((string)head=="read")checks|=4;
        strings[0]="changed";if((string)head=="changed")checks|=8;
        var records=new[]{new Immutable(23)};if(InRead(in records[0])==23)checks|=16;
        ref readonly Immutable record=ref records[0];if(record.Read()==23)checks|=32;
        int? optional=5;if(optional.GetValueOrDefault()==5)checks|=64;
        if(view[0] is string && records[0].Read()==23)checks|=128;
        return checks;
    }
    private struct Key : IComparable<Key> {public int Value;public int CompareTo(Key other)=>Value<other.Value?-1:Value>other.Value?1:0;}
    private sealed class Descending : IComparer<int> {public int Compare(int a,int b)=>a>b?-1:a<b?1:0;}
    private sealed class Broken : IComparer<int> {public int Compare(int a,int b)=>throw new ApplicationException("comparison");}
    private enum Code:byte {Low=1,High=200}
    public static int Sort()
    {
        int checks=0;var list=new List<int>(new[]{9,1,7,3,5});list.Sort();
        if(list[0]==1 && list[4]==9 && list.BinarySearch(5)==2 && list.BinarySearch(4)==~2)checks|=1;
        var iterator=list.GetEnumerator();list.Sort(new Descending());
        try{iterator.MoveNext();}catch(InvalidOperationException){if(list[0]==9)checks|=2;}
        int[] range=new[]{99,3,1,2,88};Array.Sort(range,1,3,null);
        if(range[0]==99 && range[1]==1 && range[3]==3 && range[4]==88 && Array.BinarySearch(range,1,3,2,null)==2)checks|=4;
        double[] values=new[]{double.PositiveInfinity,1.0,double.NaN,-0.0,-3.0};Array.Sort(values);
        if(double.IsNaN(values[0]) && values[1]==-3 && values[2]==0 && values[4]==double.PositiveInfinity)checks|=8;
        var keys=new List<Key>(new[]{new Key{Value=8},new Key{Value=2}});keys.Sort();if(keys[0].Value==2)checks|=16;
        var nullable=new List<Key?>(new Key?[]{new Key{Value=7},null,new Key{Value=1}});nullable.Sort();if(!nullable[0].HasValue && nullable[1]!.Value.Value==1)checks|=32;
        try{list.Sort(new Broken());}catch(InvalidOperationException e){if(e.InnerException is ApplicationException)checks|=64;}
        var boxed=new ArrayList(new object?[]{Code.High,Code.Low});boxed.Sort();if((Code)boxed[0]! ==Code.Low)checks|=128;
        return checks;
    }
    public static int ArrayLists()
    {
        int checks=0;IList list=new ArrayList();list.Add(4);list.Add(null);list.Add(1);
        ((ArrayList)list).Sort();if(list[0]==null && (int)list[1]! ==1)checks|=1;
        if(((ArrayList)list).BinarySearch(4)==2 && !list.IsFixedSize && !list.IsReadOnly)checks|=2;
        var original=(ArrayList)list;int[] copy=new int[2];original.CopyTo(1,copy,0,2);if(copy[0]==1 && copy[1]==4)checks|=4;
        object?[] objects=new object?[3];((ICollection)list).CopyTo(objects,0);if(objects[0]==null && (int)objects[2]! ==4)checks|=8;
        try{original.Sort(-1,1,null);}catch(ArgumentOutOfRangeException){checks|=16;}
        try{original.BinarySearch(0,99,1,null);}catch(ArgumentException){checks|=32;}
        string[] strings=new[]{"c","a","b"};Array.Sort(strings);if(strings[0]=="a" && Array.BinarySearch(strings,"b")==1)checks|=64;
        if(Comparer<int>.Default.Compare(int.MinValue,int.MaxValue)<0 && Comparer<Code>.Default.Compare(Code.High,Code.Low)>0)checks|=128;
        return checks;
    }
    private sealed class Collisions : System.Collections.IEqualityComparer
    {
        public new bool Equals(object? a,object? b)=>object.Equals(a,b);
        public int GetHashCode(object key)=>1;
    }
    public static int Table()
    {
        int checks=0;IDictionary table=new Hashtable(0,new Collisions());table.Add("a",1);table["b"]=null;table["c"]=3;
        if(table.Count==3 && table.Contains("b") && table["missing"]==null)checks|=1;
        table["a"]=9;if((int)table["a"]! ==9 && table.Count==3)checks|=2;
        table.Remove("b");table["d"]=4;if(!table.Contains("b") && table.Count==3)checks|=4;
        int sum=0;IDictionaryEnumerator iterator=table.GetEnumerator();while(iterator.MoveNext())sum+=(int)iterator.Value!;if(sum==16)checks|=8;
        object[] keys=new object[3];table.Keys.CopyTo(keys,0);if(table.Keys.Count==3 && table.Values.Count==3 && object.ReferenceEquals(table.SyncRoot,table.Keys.SyncRoot))checks|=16;
        DictionaryEntry[] entries=new DictionaryEntry[3];table.CopyTo(entries,0);sum=0;for(int i=0;i<entries.Length;i++)sum+=(int)entries[i].Value!;if(sum==16)checks|=32;
        object[] boxes=new object[3];table.CopyTo(boxes,0);if(boxes[0] is DictionaryEntry)checks|=64;
        var clone=(Hashtable)((Hashtable)table).Clone();clone["a"]=21;if((int)table["a"]! ==9 && (int)clone["a"]! ==21)checks|=128;
        return checks;
    }
    public static int TableErrors()
    {
        int checks=0;var table=new Hashtable();table["a"]=1;
        try{table.Add("a",2);}catch(ArgumentException){if((int)table["a"]! ==1)checks|=1;}
        try{table.Add(null!,2);}catch(ArgumentNullException){checks|=2;}
        try{_=table[null!];}catch(ArgumentNullException){checks|=4;}
        var iterator=table.GetEnumerator();try{_=iterator.Entry;}catch(InvalidOperationException){checks|=8;}
        iterator.MoveNext();table["a"]=3;try{iterator.MoveNext();}catch(InvalidOperationException){checks|=16;}
        iterator=table.GetEnumerator();table.Clear();try{iterator.MoveNext();}catch(InvalidOperationException){checks|=32;}
        table["x"]=4;table["y"]=null;if(table.ContainsValue(null) && table.ContainsValue(4))checks|=64;
        try{table.CopyTo(new object[1],0);}catch(ArgumentException){checks|=128;}
        return checks;
    }
}
