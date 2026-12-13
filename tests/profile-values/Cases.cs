namespace ProfileValues;
public static class Cases
{
    [System.Flags] private enum Access : byte { None=0,Read=1,Write=2,Execute=4,All=7 }
    private enum Signed : sbyte { Minus=-1,One=1 }
    private enum Alias { Zero=0,AliasZero=0,One=1,AliasOne=1,Two=2,AliasTwo=2 }
    [System.Flags] private enum AliasFlags { Zero=0,AliasZero=0,One=1,AliasOne=1,Two=2,AliasTwo=2 }
    private enum Wide : ulong { High=0x8000000000000000UL,Max=ulong.MaxValue }
    private enum Short : short { Minimum=short.MinValue }
    private enum UnsignedShort : ushort { Maximum=ushort.MaxValue }
    private enum Long : long { Minimum=long.MinValue }
    private enum Unsigned : uint { Maximum=uint.MaxValue }
    private struct Comparable : System.IComparable<Comparable> { public int Value; public int CompareTo(Comparable other)=>Value-other.Value; }
    // CPU-model-only: the harness deliberately limits this case to a 4 KiB heap.
    public static int NullableOom()
    {
        object?[] retained=new object?[256];
        bool failed=false;
        try {for(int i=0;i<retained.Length;i++) {int? value=i;retained[i]=value;}}
        catch(System.OutOfMemoryException) {failed=true;}
        int? empty=null; object? none=empty;
        for(int i=0;i<retained.Length;i++)retained[i]=null;
        int? next=27;object? boxed=next;
        return failed && none==null && (int?)boxed==27 ? 255 : -1;
    }
    public static int NullableComparisons()
    {
        int checks=0;
        if(System.Nullable.Equals<int>(null,null) && !System.Nullable.Equals<int>(3,null) && System.Nullable.Equals<int>(3,3))checks|=1;
        if(System.Nullable.Compare<int>(null,null)==0 && System.Nullable.Compare<int>(null,3)<0 && System.Nullable.Compare<int>(3,null)>0)checks|=2;
        if(System.Nullable.Compare<int>(-1,1)<0 && System.Nullable.Compare<uint>(uint.MaxValue,0)>0)checks|=4;
        if(System.Nullable.Compare<long>(long.MinValue,long.MaxValue)<0 && System.Nullable.Compare<ulong>(ulong.MaxValue,0)>0)checks|=8;
        if(System.Nullable.Compare<double>(double.NaN,1)<0 && System.Nullable.Compare<double>(1,double.NaN)>0 && System.Nullable.Compare<double>(double.NaN,double.NaN)==0)checks|=16;
        if(System.Nullable.Compare<Signed>(Signed.Minus,Signed.One)<0 && System.Nullable.Compare<Access>(Access.All,Access.Read)>0)checks|=32;
        if(System.Nullable.Compare<Comparable>(new Comparable{Value=3},new Comparable{Value=8})<0)checks|=64;
        try{_=System.Nullable.Compare<Record>(new Record(),new Record());}catch(System.ArgumentException){checks|=128;}
        return checks;
    }
    public static int EnumEdges()
    {
        int checks=0;
        if(Alias.One.ToString()=="One" && Alias.One.ToString("F")=="AliasOne" && AliasFlags.One.ToString()=="AliasOne" && ((AliasFlags)3).ToString()=="AliasOne, AliasTwo")checks|=1;
        if(AliasFlags.Zero.ToString()=="Zero" && ((Alias)3).ToString()=="3" && ((Alias)3).ToString("F")=="AliasOne, AliasTwo")checks|=2;
        if(Wide.High.ToString("D")=="9223372036854775808" && Wide.Max.ToString("X")=="FFFFFFFFFFFFFFFF" && Wide.Max.ToString()=="Max")checks|=4;
        if(Short.Minimum.ToString("D")=="-32768" && Short.Minimum.ToString("x")=="8000" && UnsignedShort.Maximum.ToString("D")=="65535")checks|=8;
        if(Long.Minimum.ToString("D")=="-9223372036854775808" && Long.Minimum.ToString("X")=="8000000000000000")checks|=16;
        if(Unsigned.Maximum.ToString("D")=="4294967295" && Unsigned.Maximum.ToString("X")=="FFFFFFFF" && ((Signed)(-2)).ToString()=="-2")checks|=32;
        bool invalid=false;try{_=Access.Read.ToString("Q");}catch(System.FormatException){invalid=true;}
        if(invalid && Access.All.ToString("g")=="All" && ((Access)3).ToString("f")=="Read, Write")checks|=64;
        if(((Access)0).ToString("X")=="00" && ((Alias)0).ToString("X")=="00000000")checks|=128;
        return checks;
    }
    private struct Record { public string Text; public int Value; public override string ToString()=>Text; }
    private static int ConstrainedCount<T>(T value) where T:System.Collections.Generic.ICollection<int> => value.Count;
    public static int Bridges()
    {
        int checks=0;
        Record? value=new Record { Text="rooted",Value=17 };
        var storage=new Record?[2]; storage[1]=value;
        object? boxed=storage[1];
        for(int i=0;i<12;i++) { object temporary=new Record {Text="temporary"+i.ToString(),Value=i}; if(temporary==null) return -1; }
        Record? restored=(Record?)boxed;
        if(restored.HasValue && restored.Value.Text=="rooted" && restored.Value.Value==17 && !storage[0].HasValue) checks|=1;
        int? number=31,empty=null;
        if(number.ToString()=="31" && empty.ToString()=="" && number.Equals((object)31) && !empty.Equals((object)31) && empty.Equals(null) && number.GetHashCode()==31) checks|=2;
        if(value.ToString()=="rooted" && restored.Value.ToString()=="rooted") checks|=4;
        int[] numbers=new[]{2,4};
        System.Collections.IList list=numbers;
        list[0]=7;
        if((int)list[0]! ==7 && list.Count==2 && list.IsFixedSize && !list.IsReadOnly && object.ReferenceEquals(list.SyncRoot,numbers) && !list.IsSynchronized && list.Contains(4) && !list.Contains("4")) checks|=8;
        var iterator=((System.Collections.IEnumerable)numbers).GetEnumerator();
        bool invalid=false;try{_=iterator.Current;}catch(System.InvalidOperationException){invalid=true;}
        int sum=0;while(iterator.MoveNext())sum+=(int)iterator.Current!;
        iterator.Reset();if(invalid && sum==11 && iterator.MoveNext() && (int)iterator.Current! ==7)checks|=16;
        if(ConstrainedCount(numbers)==2 && ((object)numbers) is System.Collections.Generic.IReadOnlyList<int> && !(((object)numbers) is System.Collections.Generic.IList<long>)) checks|=32;
        string[] names=new[]{"alpha","beta"};
        System.Collections.Generic.IList<object> view=names;
        view[0]="gamma"; bool mismatch=false;
        try{view[0]=new object();}catch(System.ArrayTypeMismatchException){mismatch=true;}
        int count=0;foreach(object name in (System.Collections.Generic.IEnumerable<object>)names)if(name is string)count++;
        if(mismatch && names[0]=="gamma" && count==2 && view.Contains("beta") && object.ReferenceEquals(names,view))checks|=64;
        System.Collections.Generic.IList<Record?> nullableView=storage;
        nullableView[0]=new Record {Text="array",Value=5};
        if(nullableView[0].Value.Text=="array" && nullableView[1].Value.Value==17)checks|=128;
        return checks;
    }
    public static int Formatting()
    {
        int checks=0;
        Access value=Access.Read|Access.Write;
        if(value.ToString()=="Read, Write" && value.ToString("F")=="Read, Write") checks|=1;
        if(value.ToString("d")=="3" && value.ToString("x")=="03") checks|=2;
        if(((Access)8).ToString()=="8" && Access.None.ToString()=="None") checks|=4;
        Signed negative=Signed.Minus;
        if(negative.ToString()=="Minus" && negative.ToString("D")=="-1" && negative.ToString("X")=="FF") checks|=8;
        object boxed=value;
        System.Enum asEnum=value;
        System.Enum conditional=value==Access.Read ? Access.Read : Signed.One;
        if(boxed.ToString()=="Read, Write" && asEnum.ToString("X")=="03" && conditional.ToString()=="One" && boxed is System.Enum && !(((object)3) is System.Enum)) checks|=16;
        try { _=value.ToString("bad"); } catch(System.FormatException) { checks|=32; }
        if($"[{value}]"=="[Read, Write]" && $"{value:X}"=="03") checks|=64;
        if(value.ToString((string?)null)=="Read, Write" && value.ToString("")=="Read, Write") checks|=128;
        return checks;
    }
    public static int Run()
    {
        int checks = 0;
        int? a = 42, b = null;
        if (a.HasValue && a.Value == 42 && !b.HasValue) checks |= 1;
        if (b.GetValueOrDefault() == 0 && b.GetValueOrDefault(9) == 9) checks |= 2;
        if ((a + 3) == 45 && (b + a) == null && (b ?? a) == 42) checks |= 4;
        object? x = a, y = b;
        if (x is int && y == null && (int)x == 42) checks |= 8;
        if ((int?)x == 42 && (int?)y == null && x is int?) checks |= 16;
        try { _ = b.Value; } catch (System.InvalidOperationException) { checks |= 32; }
        try { _ = (long?)x; } catch (System.InvalidCastException) { checks |= 64; }
        int[] values = new[] { 3, 5, 9 };
        System.Collections.Generic.IList<int> list = values;
        System.Collections.Generic.IEnumerable<int> sequence = values;
        int sum=0; foreach(int value in sequence) sum+=value;
        list[1]=7;
        var copy = new int[4]; list.CopyTo(copy,1);
        bool fixedSize=false; try { list.Add(12); } catch(System.NotSupportedException) { fixedSize=true; }
        if (sum==17 && values[1]==7 && copy[2]==7 && list.Count==3 && list.IsReadOnly && list.IndexOf(9)==2 && fixedSize && object.ReferenceEquals(values,list)) checks |= 128;
        return checks;
    }
}
