using System;using System.Collections.Generic;
namespace TypeMetadataTests;
public enum Code:ushort{One=1,Two=2}
public enum Signed:long{Zero=0,Min=long.MinValue,Minus=-1,Alias=0}
public enum Empty:byte{}
public enum Wide:ulong{Max=ulong.MaxValue,Zero=0,High=1UL<<63}
public enum Small:sbyte{Minus=-1,Zero=0,One=1}
public enum Bytes:byte{Zero=0,One=1,Max=255}
public enum Other:byte{One=1}
[Flags]public enum Options:ushort{None=0,One=1,Two=2,Both=3}
public enum ShortCode:short{Zero=0,One=1,Minus=-1,Min=short.MinValue}
public enum UShortCode:ushort{Zero=0,One=1,Max=ushort.MaxValue}
public enum IntCode:int{Zero=0,One=1,Minus=-1,Min=int.MinValue}
public enum UIntCode:uint{Zero=0,One=1,Max=uint.MaxValue}
[Flags]public enum UnicodeState {Å=1,Σ=2,Реле=4,Étage=8,ß=16,K=32,Ա=64,Ⴀ=128,Ა=256,Ꭰ=512,Աlias=64}
public enum AsciiState {I=1,S=2,K=3}
// Renamed by the test harness through Cecil: Roslyn does not accept astral
// identifier characters, but the CLR metadata format does.
[Flags]public enum AstralState {MetadataDeseret=1,MetadataOsage=2,MetadataAdlam=4,MetadataWarang=8,MetadataHungarian=16,MetadataVithkuqi=32}
public interface IMarker{}
public class Node:IMarker{}
public class Child:Node{}
public class UserFailure:Exception{}
public struct Value{public int Number;}
public static class Cases
{
    public static int TypeCodes()
    {
        int bits=0;
        Type[] scalars={typeof(bool),typeof(char),typeof(sbyte),typeof(byte),typeof(short),typeof(ushort),typeof(int),typeof(uint),typeof(long),typeof(ulong),typeof(float),typeof(double),typeof(string)};
        int[] codes={3,4,5,6,7,8,9,10,11,12,13,14,18};
        bool ok=true;for(int i=0;i<scalars.Length;i++)if((int)Type.GetTypeCode(scalars[i])!=codes[i])ok=false;if(ok)bits|=1;
        Type[] enums={typeof(Small),typeof(Bytes),typeof(ShortCode),typeof(UShortCode),typeof(IntCode),typeof(UIntCode),typeof(Signed),typeof(Wide)};int[] underlying={5,6,7,8,9,10,11,12};
        ok=true;for(int i=0;i<enums.Length;i++)if((int)Type.GetTypeCode(enums[i])!=underlying[i])ok=false;if(ok)bits|=2;
        if((int)Type.GetTypeCode(null)==0 && (int)Type.GetTypeCode(typeof(void))==1)bits|=4;
        Type[] objects={typeof(object),typeof(Node),typeof(IMarker),typeof(Value),typeof(int[]),typeof(int?),typeof(List<int>),typeof(IntPtr),typeof(UIntPtr),typeof(Enum)};
        ok=true;foreach(Type type in objects)if((int)Type.GetTypeCode(type)!=1)ok=false;if(ok)bits|=8;
        object[] values={true,'x',(byte)9,(short)-7,13,14UL,"text",Small.Minus,new Node(),new Value(),new int[0]};int[] actual={3,4,6,7,9,12,18,5,1,1,1};
        ok=true;for(int i=0;i<values.Length;i++){GC.Collect();if((int)Type.GetTypeCode(values[i].GetType())!=actual[i])ok=false;}if(ok)bits|=16;
        if((int)TypeCode.Empty==0 && (int)TypeCode.Object==1 && (int)TypeCode.DBNull==2 && (int)TypeCode.Decimal==15 && (int)TypeCode.DateTime==16 && (int)TypeCode.String==18)bits|=32;
        if((int)Type.GetTypeCode(typeof(TypeCode))==9 && (int)Type.GetTypeCode(typeof(List<string>))==1)bits|=64;
        if((int)Type.GetTypeCode(typeof(int[][]))==1 && (int)Type.GetTypeCode(typeof(UserFailure))==1)bits|=128;
#if BINARY_TYPE_PROFILE
        if((int)Type.GetTypeCode(typeof(DateTime))!=16 || (int)Type.GetTypeCode(typeof(TimeSpan))!=1)return -90;
#endif
        return bits;
    }
    private static object Generic<T>()=>typeof(T);
    public static int Identity()
    {
        int flags=0;
        if(typeof(int)==typeof(int) && typeof(int)!=typeof(uint))flags|=1;
        if(object.ReferenceEquals(typeof(Node),Generic<Node>()))flags|=2;
        if(typeof(int).Name=="Int32" && typeof(int).FullName=="System.Int32" && typeof(int).Namespace=="System")flags|=4;
        if(typeof(Node).FullName=="TypeMetadataTests.Node" && typeof(Node).Name=="Node")flags|=8;
        if(typeof(int).IsValueType && typeof(int).IsPrimitive && !typeof(int).IsClass)flags|=16;
        if(typeof(Code).IsEnum && typeof(Code).IsValueType && !typeof(Code).IsPrimitive && typeof(Code).Name=="Code" && typeof(Code).FullName=="TypeMetadataTests.Code")flags|=32;
        if(typeof(IMarker).IsInterface && !typeof(IMarker).IsClass && typeof(Node).IsClass)flags|=64;
        if(typeof(void).Name=="Void" && typeof(void).IsValueType && typeof(void).IsPrimitive)flags|=128;
        return flags;
    }
    public static int Related()
    {
        int flags=0;
        if(typeof(int[]).IsArray && typeof(int[]).GetElementType()==typeof(int) && typeof(int[]).Name=="Int32[]")flags|=1;
        if(typeof(Node[][]).GetElementType()==typeof(Node[]) && typeof(Node[][]).FullName=="TypeMetadataTests.Node[][]")flags|=2;
        if(Nullable.GetUnderlyingType(typeof(long?))==typeof(long) && Nullable.GetUnderlyingType(typeof(long))==null)flags|=4;
        if(typeof(Code).GetEnumUnderlyingType()==typeof(ushort))flags|=8;
        if(typeof(List<int>).IsGenericType && typeof(List<int>).Name=="List`1" && typeof(List<int>)!=typeof(List<uint>))flags|=16;
        if(object.ReferenceEquals(typeof(int),Type.GetTypeFromHandle(typeof(int).TypeHandle)))flags|=32;
        if(typeof(int).TypeHandle.Equals((object)typeof(int).TypeHandle) && typeof(int).TypeHandle.GetHashCode()==typeof(int).TypeHandle.GetHashCode())flags|=64;
        if(typeof(Value).IsValueType && !typeof(Value).IsPrimitive && typeof(Value).GetElementType()==null)flags|=128;
        return flags;
    }
    public static int Errors()
    {
        int flags=0;
        try{Nullable.GetUnderlyingType(null!);}catch(ArgumentNullException e){if(e.ParamName=="nullableType")flags|=1;}
        try{typeof(int).GetEnumUnderlyingType();}catch(ArgumentException){flags|=2;}
        if(Type.GetTypeFromHandle(default)==null)flags|=4;
        return flags==7?255:flags;
    }
    public static int Assignability()
    {
        int flags=0;
        if(typeof(IMarker).IsAssignableFrom(typeof(Node)) && !typeof(Node).IsAssignableFrom(typeof(IMarker)))flags|=1;
        if(typeof(object).IsAssignableFrom(typeof(int)) && !typeof(int).IsAssignableFrom(typeof(object)))flags|=2;
        if(typeof(int?).IsAssignableFrom(typeof(int)) && !typeof(int).IsAssignableFrom(typeof(int?)))flags|=4;
        if(typeof(IEnumerable<object>).IsAssignableFrom(typeof(List<string>)))flags|=8;
        if(typeof(object[]).IsAssignableFrom(typeof(Node[])) && !typeof(Node[]).IsAssignableFrom(typeof(object[])))flags|=16;
        if(!typeof(int).IsAssignableFrom(typeof(Code)) && !typeof(Code).IsAssignableFrom(typeof(ushort)))flags|=32;
        if(typeof(int).IsAssignableFrom(typeof(int)) && !typeof(int).IsAssignableFrom(null))flags|=64;
        if(typeof(IReadOnlyList<object>).IsAssignableFrom(typeof(string[])))flags|=128;
        return flags;
    }
    public static int Builtins()
    {
        int flags=0;
        if(typeof(Action).Name=="Action" && typeof(IDisposable).IsInterface && typeof(IDisposable).FullName=="System.IDisposable")flags|=1;
        if(typeof(IComparable<int>).IsAssignableFrom(typeof(int)) && !typeof(IComparable<uint>).IsAssignableFrom(typeof(int)))flags|=2;
        if(typeof(IEquatable<double>).IsAssignableFrom(typeof(double)))flags|=4;
        if(typeof(IEnumerable<char>).IsAssignableFrom(typeof(string)))flags|=8;
        if(typeof(ICloneable).IsAssignableFrom(typeof(int[])) && typeof(ICloneable).IsAssignableFrom(typeof(string)))flags|=16;
        if(typeof(System.Collections.IList).IsAssignableFrom(typeof(Array)))flags|=32;
        if(typeof(IComparable).IsAssignableFrom(typeof(Code)) && !typeof(IComparable<Code>).IsAssignableFrom(typeof(Code)))flags|=64;
        if(typeof(Type).FullName=="System.Type" && typeof(RuntimeTypeHandle).IsValueType)flags|=128;
        return flags;
    }
    public static int Instances()
    {
        uint hash=2166136261;
        var list=new List<string>();list.Add("b");
        object[] values={new Child(),new Node(),new Value{Number=7},42,Code.One,"text",new string[]{"a"},list,new int[0],new uint[0],new Code[0],new ushort[0],new UserFailure(),new Action(()=>{}),double.NaN,(nint)1};
        Type[] types={typeof(object),typeof(Node),typeof(Child),typeof(IMarker),typeof(Value),typeof(int),typeof(int?),typeof(ushort),typeof(Code),typeof(Enum),typeof(string),typeof(object[]),typeof(string[]),typeof(IEnumerable<object>),typeof(IReadOnlyList<object>),typeof(int[]),typeof(uint[]),typeof(Code[]),typeof(ushort[]),typeof(Action),typeof(UserFailure),typeof(Exception),typeof(ValueType),typeof(ICloneable),typeof(IEnumerable<int>),typeof(IEnumerable<uint>),typeof(double),typeof(IntPtr)};
        // Stable desktop .NET instance masks, also revalidated by the CLR oracle.
        // A failing row identifies the exact object/type pair rather than only
        // returning an opaque aggregate hash.
        int[] expectedMasks={65535,3,1,3,4,8,8,0,16,16,32,64,64,192,192,768,768,3072,3072,8192,4096,4096,49180,12128,768,768,16384,32768};
        int row=0;
        foreach(Type type in types){
            if(type.IsInstanceOfType(null))return 1;
            // Record actual answers; the runner compares this whole matrix
            // with desktop .NET rather than another NilFramework metadata helper.
            int mask=0,index=0;
            foreach(object value in values){GC.Collect();bool answer=type.IsInstanceOfType(value);if(answer)mask|=1<<index;index++;hash=unchecked((hash^(answer?1U:0U))*16777619);}
            if(mask!=expectedMasks[row])return 0x40000000|(row<<16)|mask;
            row++;
        }
        object? missing=(int?)null;object present=(int?)3;
        if(typeof(int?).IsInstanceOfType(missing) || !typeof(int?).IsInstanceOfType(present) || typeof(ushort).IsInstanceOfType(Code.One))return 3;
        if(!typeof(IMarker).IsInstanceOfType(new Child()) || typeof(Child).IsInstanceOfType(new Node()))return 4;
        return unchecked((int)hash);
    }
    public static int ProfileLimits()
    {
        int flags=0;
        try{_=typeof(List<int>).FullName;}catch(NotSupportedException){flags|=1;}
        try{_=typeof(List<int>[]).FullName;}catch(NotSupportedException){flags|=2;}
        if(typeof(List<int>).IsGenericType && !typeof(List<int>[]).IsGenericType)flags|=4;
        return flags==7?255:flags;
    }
    public static int EnumTypes()
    {
        int flags=0;string[] names=Enum.GetNames(typeof(Code));
        if(names.Length==2 && names[0]=="One" && names[1]=="Two")flags|=1;
        var values=(Code[])Enum.GetValues(typeof(Code));if(values.Length==2 && values[0]==Code.One && values[1]==Code.Two)flags|=2;
        names[0]="changed";if(typeof(Code).GetEnumNames()[0]=="One" && typeof(Code).GetEnumValues() is Code[])flags|=4;
        if(Enum.GetUnderlyingType(typeof(Code))==typeof(ushort) && Enum.GetUnderlyingType(typeof(Signed))==typeof(long))flags|=8;
        var signed=(Signed[])Enum.GetValues(typeof(Signed));if(signed.Length==4 && signed[0]==0 && signed[1]==0 && signed[2]==Signed.Min && signed[3]==Signed.Minus)flags|=16;
        var wide=(Wide[])typeof(Wide).GetEnumValues();if(wide[0]==Wide.Zero && wide[1]==Wide.High && wide[2]==Wide.Max)flags|=32;
        if(Enum.GetNames(typeof(Empty)).Length==0 && ((Empty[])Enum.GetValues(typeof(Empty))).Length==0)flags|=64;
        values[0]=Code.Two;if(((Code[])Enum.GetValues(typeof(Code)))[0]==Code.One)flags|=128;
        return flags;
    }
    public static int EnumErrors()
    {
        int flags=0;
        try{Enum.GetNames(null!);}catch(ArgumentNullException e){if(e.ParamName=="enumType")flags|=1;}
        try{Enum.GetValues(typeof(int));}catch(ArgumentException e){if(e.ParamName=="enumType")flags|=2;}
        try{Enum.GetUnderlyingType(null!);}catch(ArgumentNullException e){if(e.ParamName=="enumType")flags|=4;}
        try{typeof(int).GetEnumNames();}catch(ArgumentException){flags|=8;}
        try{typeof(int).GetEnumValues();}catch(ArgumentException){flags|=16;}
        if(Enum.GetNames(typeof(Code)).Length==2)flags|=32;
        try{Enum.GetValues(null!);}catch(ArgumentNullException e){if(e.ParamName=="enumType")flags|=64;}
        try{Enum.GetUnderlyingType(typeof(string));}catch(ArgumentException e){if(e.ParamName=="enumType")flags|=128;}
        return flags;
    }
    public static int EnumValuesOnly()=>((Wide[])Enum.GetValues(typeof(Wide)))[2]==Wide.Max?255:-1;
    private static Type TypeOf<T>(T value)=>value!.GetType();
    private static Type KnownType<T>(T value)where T:struct=>value.GetType();
    public static int KnownTypeOnly()=>KnownType(7).Name=="Int32"?255:0;
    public static int TypeWithoutTokens()=>new Child().GetType().Name=="Child" && 7.GetType().FullName=="System.Int32"?255:0;
    public static int ObjectTypes()
    {
        int flags=0;object value=new Child();
        if(value.GetType()==typeof(Child) && ((Node)value).GetType()==typeof(Child))flags|=1;
        if(((object)Code.One).GetType()==typeof(Code) && ((object)1).GetType()==typeof(int))flags|=2;
        if(((object)"text").GetType()==typeof(string) && ((object)new byte[2]).GetType()==typeof(byte[]))flags|=4;
        if(TypeOf(new Value{Number=3})==typeof(Value) && TypeOf(7UL)==typeof(ulong))flags|=8;
        int? present=7;if(TypeOf(present)==typeof(int))flags|=16;
        try{int? absent=null;TypeOf(absent);}catch(NullReferenceException){flags|=32;}
        if(((object)new ArgumentNullException("x")).GetType()==typeof(ArgumentNullException))flags|=64;
        Action action=()=>{};if(((object)action).GetType()==typeof(Action) && new object().GetType()==typeof(object))flags|=128;
        return flags;
    }
    public static int ObjectTypeEdges()
    {
        int flags=0;object[] alias=new string[1];
        try{alias[0]=new object();}catch(ArrayTypeMismatchException e){if(e.GetType()==typeof(ArrayTypeMismatchException))flags|=1;}
        Exception error=new UserFailure();if(error.GetType()==typeof(UserFailure))flags|=2;
        if(((object)new Value[2]).GetType()==typeof(Value[]))flags|=4;
        int[] original=new int[2];uint[] view=(uint[])(object)original;if(view.GetType()==typeof(int[]))flags|=8;
        var list=new List<string>();IEnumerable<object> sequence=list;if(sequence.GetType()==typeof(List<string>))flags|=16;
        Func<int> action=()=>1;if(action.GetType()==typeof(Func<int>))flags|=32;
        try{object? empty=null;empty!.GetType();}catch(NullReferenceException){flags|=64;}
        if(typeof(Type).IsAssignableFrom(typeof(Code).GetType()))flags|=128;
        return flags;
    }
    public static int EnumObjectNames()
    {
        int flags=0;
        if(Enum.GetName(typeof(Bytes),1)=="One" && Enum.GetName(typeof(Bytes),Other.One)=="One")flags|=1;
        if(Enum.GetName(typeof(Bytes),255L)=="Max" && Enum.GetName(typeof(Bytes),256L)==null && Enum.GetName(typeof(Bytes),-1)==null)flags|=2;
        if(Enum.GetName(typeof(Small),-1L)=="Minus" && Enum.GetName(typeof(Small),ulong.MaxValue)=="Minus" && Enum.GetName(typeof(Small),(byte)255)==null)flags|=4;
        if(Enum.GetName(typeof(Signed),ulong.MaxValue)=="Minus" && Enum.GetName(typeof(Wide),-1L)=="Max")flags|=8;
        if(Enum.GetName(typeof(Bytes),(char)1)=="One" && Enum.GetName(typeof(Code),(uint)2)=="Two")flags|=16;
        if(typeof(Bytes).GetEnumName((short)1)=="One")flags|=32;
        try{Enum.GetName(typeof(Bytes),"One");}catch(ArgumentException e){if(e.ParamName=="value")flags|=64;}
        try{Enum.GetName(typeof(Bytes),true);}catch(ArgumentException e){if(e.ParamName=="value")flags|=128;}
        return flags;
    }
    public static int EnumDefinedObjects()
    {
        int flags=0;
        if(Enum.IsDefined(typeof(Bytes),Bytes.One) && Enum.IsDefined(typeof(Bytes),(byte)255))flags|=1;
        if(Enum.IsDefined(typeof(Bytes),"One") && !Enum.IsDefined(typeof(Bytes),"one") && !Enum.IsDefined(typeof(Bytes),"1"))flags|=2;
        if(!Enum.IsDefined(typeof(Bytes),(byte)2) && typeof(Small).IsEnumDefined((sbyte)-1))flags|=4;
        try{Enum.IsDefined(typeof(Bytes),Other.One);}catch(ArgumentException e){if(e.ParamName==null)flags|=8;}
        try{Enum.IsDefined(typeof(Bytes),1);}catch(ArgumentException e){if(e.ParamName==null)flags|=16;}
        try{Enum.IsDefined(typeof(Bytes),true);}catch(InvalidOperationException){flags|=32;}
        try{Enum.IsDefined(typeof(Bytes),new Node());}catch(InvalidOperationException){flags|=64;}
        try{Enum.IsDefined(typeof(Bytes),null!);}catch(ArgumentNullException e){if(e.ParamName=="value")flags|=128;}
        return flags;
    }
    public static int EnumParseObjects()
    {
        int flags=0;object parsed=Enum.Parse(typeof(Bytes),"One");
        if(parsed is Bytes && (Bytes)parsed==Bytes.One && parsed.GetType()==typeof(Bytes))flags|=1;
        if((Options)Enum.Parse(typeof(Options),"One, Two")==Options.Both)flags|=2;
        if((Bytes)Enum.Parse(typeof(Bytes),"one",true)==Bytes.One)flags|=4;
        if((Signed)Enum.Parse(typeof(Signed),"-9223372036854775808")==Signed.Min)flags|=8;
        if((Wide)Enum.Parse(typeof(Wide),"18446744073709551615")==Wide.Max)flags|=16;
        if((Bytes)Enum.Parse(typeof(Bytes),"42")== (Bytes)42)flags|=32;
        try{Enum.Parse(typeof(Bytes),"256");}catch(OverflowException){flags|=64;}
        try{Enum.Parse(typeof(Bytes),"one");}catch(ArgumentException e){if(e.ParamName==null)flags|=128;}
        return flags;
    }
    public static int EnumObjectErrors()
    {
        int flags=0;
        try{Enum.GetName(null!,null!);}catch(ArgumentNullException e){if(e.ParamName=="enumType")flags|=1;}
        try{Enum.GetName(typeof(int),null!);}catch(ArgumentNullException e){if(e.ParamName=="value")flags|=2;}
        try{Enum.GetName(typeof(int),"x");}catch(ArgumentException e){if(e.ParamName=="value")flags|=4;}
        try{Enum.IsDefined(typeof(int),null!);}catch(ArgumentNullException e){if(e.ParamName=="value")flags|=8;}
        try{Enum.IsDefined(typeof(int),"x");}catch(ArgumentException e){if(e.ParamName=="enumType")flags|=16;}
        try{Enum.Parse(null!,null!);}catch(ArgumentNullException e){if(e.ParamName=="value")flags|=32;}
        try{Enum.Parse(null!,"x");}catch(ArgumentNullException e){if(e.ParamName=="enumType")flags|=64;}
        try{Enum.GetName(typeof(Bytes),1.0);}catch(ArgumentException e){if(e.ParamName=="value")flags|=128;}
        return flags;
    }
    private static int Mix(int hash,string? text){hash=unchecked(hash*31+(text==null?-1:text.Length));if(text!=null)for(int i=0;i<text.Length;i++)hash=unchecked(hash*31+text[i]);return hash;}
    public static int MatrixByte()=>EnumMatrix(typeof(Bytes));
    public static int MatrixSByte()=>EnumMatrix(typeof(Small));
    public static int MatrixShort()=>EnumMatrix(typeof(ShortCode));
    public static int MatrixUShort()=>EnumMatrix(typeof(UShortCode));
    public static int MatrixInt()=>EnumMatrix(typeof(IntCode));
    public static int MatrixUInt()=>EnumMatrix(typeof(UIntCode));
    public static int MatrixLong()=>EnumMatrix(typeof(Signed));
    public static int MatrixULong()=>EnumMatrix(typeof(Wide));
    private static int EnumMatrix(Type target)
    {
        object?[] values={null,"One","one","1",(byte)0,(byte)1,(byte)255,(sbyte)-1,(short)-1,short.MinValue,(ushort)65535,0,1,255,256,-1,int.MinValue,uint.MaxValue,long.MinValue,-1L,ulong.MaxValue,1UL<<63,(char)1,true,1f,1d,new object(),new Value{Number=1},Bytes.One,Small.Minus,Other.One,Signed.Minus,Wide.Max};
        int hash=17;
        foreach(object? value in values){
            try{hash=Mix(hash,Enum.GetName(target,value!));}
            catch(ArgumentException e){hash=Mix(Mix(hash,e.GetType().Name),e.ParamName);}
            try{hash=unchecked(hash*31+(Enum.IsDefined(target,value!)?1:0));}
            catch(ArgumentException e){hash=Mix(Mix(hash,e.GetType().Name),e.ParamName);}
            catch(InvalidOperationException e){hash=Mix(hash,e.GetType().Name);}
        }
        return hash;
    }
    public static int EnumObjectOom()
    {
        Type target=typeof(Bytes);_=target.Name;object?[] retained=new object?[128];bool failed=false;
        try{for(int i=0;i<retained.Length;i++)retained[i]=Enum.Parse(target,"One");}
        catch(OutOfMemoryException){failed=true;}
        for(int i=0;i<retained.Length;i++)retained[i]=null;
        object parsed=Enum.Parse(target,"One");
        return failed && parsed.GetType()==target && (Bytes)parsed==Bytes.One?255:0;
    }
    public static int EnumTryParse()
    {
        int checks=0;
        if(Enum.TryParse(typeof(Bytes),"One",out object? value) && value is Bytes && (Bytes)value==Bytes.One)checks|=1;
        if(Enum.TryParse(typeof(Bytes),"oNe",true,out value) && value!.GetType()==typeof(Bytes))checks|=2;
        if(!Enum.TryParse(typeof(Bytes),"one",out value) && value==null)checks|=4;
        if(Enum.TryParse(typeof(Options),"one, TWO",true,out value) && (Options)value! ==Options.Both)checks|=8;
        if(Enum.TryParse(typeof(Signed),"-9223372036854775808",out value) && (Signed)value! ==Signed.Min)checks|=16;
        if(Enum.TryParse(typeof(Wide),"18446744073709551615",out value) && (Wide)value! ==Wide.Max)checks|=32;
        object?[] slots=new object?[1];if(Enum.TryParse(typeof(Bytes),"0",out slots[0]) && slots[0] is Bytes && (Bytes)slots[0]! ==Bytes.Zero)checks|=64;
        if(!Enum.TryParse(typeof(Bytes),"256",out slots[0]) && slots[0]==null && !Enum.TryParse(typeof(Empty),"One",out value) && value==null)checks|=128;
        return checks;
    }
    public static int EnumTryErrors()
    {
        int checks=0;object? value="sentinel";
        if(!Enum.TryParse(null!,null,out value) && value==null)checks|=1;
        if(!Enum.TryParse(typeof(int),null,true,out value) && value==null)checks|=2;
        value="sentinel";try{Enum.TryParse(null!,"",out value);}catch(ArgumentNullException e){if(e.ParamName=="enumType" && (string?)value=="sentinel")checks|=4;}
        value="sentinel";try{Enum.TryParse(typeof(int),"",true,out value);}catch(ArgumentException e){if(e.ParamName=="enumType" && (string?)value=="sentinel")checks|=8;}
        if(!Enum.TryParse(typeof(Bytes),null,out value) && value==null)checks|=16;
        if(!Enum.TryParse(typeof(Bytes),"One,missing",true,out value) && value==null)checks|=32;
        if(!Enum.TryParse(typeof(Bytes),"-1",true,out value) && value==null)checks|=64;
        if(!Enum.TryParse(typeof(Bytes)," \t ",out value) && value==null)checks|=128;
        return checks;
    }
    public static int EnumUnicode()
    {
        int checks=0;
        if(Enum.Parse<UnicodeState>("å",true)==UnicodeState.Å)checks|=1;
        if(Enum.TryParse<UnicodeState>("ς",true,out var state) && state==UnicodeState.Σ && Enum.Parse<UnicodeState>("σ",true)==state)checks|=2;
        if(Enum.TryParse(typeof(UnicodeState),"рЕЛЕ",true,out object? value) && (UnicodeState)value! ==UnicodeState.Реле)checks|=4;
        if(Enum.Parse<UnicodeState>("étAGE",true)==UnicodeState.Étage)checks|=8;
        if(Enum.TryParse(typeof(UnicodeState),"\u2003å, σ, реле\u2003",true,out value) && (UnicodeState)value! ==(UnicodeState)7)checks|=16;
        if(Enum.Parse<UnicodeState>("ա",true)==UnicodeState.Ա && Enum.Parse<UnicodeState>("ა",true)==UnicodeState.Ა)checks|=32;
        if(Enum.Parse<UnicodeState>("ⴀ",true)==UnicodeState.Ⴀ && Enum.Parse<UnicodeState>("ꭰ",true)==UnicodeState.Ꭰ)checks|=64;
        if(Enum.TryParse<UnicodeState>("աLIAS",true,out state) && state==UnicodeState.Աlias && !Enum.TryParse<UnicodeState>("å",false,out _))checks|=128;
        return checks;
    }
    public static int EnumUnicodeEdges()
    {
        int checks=0;
        if(!Enum.TryParse<AsciiState>("ı",true,out _) && !Enum.TryParse<AsciiState>("İ",true,out _))checks|=1;
        if(!Enum.TryParse<AsciiState>("ſ",true,out _) && !Enum.TryParse<AsciiState>("K",true,out _))checks|=2;
        if(!Enum.TryParse<UnicodeState>("ss",true,out _) && !Enum.TryParse<UnicodeState>("ẞ",true,out _) && Enum.Parse<UnicodeState>("ß",true)==UnicodeState.ß)checks|=4;
        if(!Enum.TryParse<UnicodeState>("A\u030a",true,out _) && !Enum.TryParse<UnicodeState>("Å",true,out _))checks|=8;
        if(!Enum.TryParse(typeof(UnicodeState),"\ud800",true,out var value) && value==null && !Enum.TryParse(typeof(UnicodeState),"\udc00",true,out value))checks|=16;
        if(!Enum.TryParse(typeof(UnicodeState),"\U00010428",true,out value) && value==null)checks|=32;
        if(!Enum.TryParse(typeof(UnicodeState),"å,missing",true,out value) && value==null)checks|=64;
        if(Enum.TryParse(typeof(UnicodeState),"K",true,out value) && (UnicodeState)value! ==UnicodeState.K && !Enum.TryParse(typeof(UnicodeState),"k",true,out value))checks|=128;
        return checks;
    }
    public static int EnumTryOom()
    {
        Type target=typeof(Bytes);_=target.Name;object?[] retained=new object?[128];bool failed=false;
        try{for(int i=0;i<retained.Length;i++)if(!Enum.TryParse(target,"One",out retained[i]))return 1;}
        catch(OutOfMemoryException){failed=true;}
        for(int i=0;i<retained.Length;i++)retained[i]=null;
        return failed && Enum.TryParse(target,"One",out object? value) && value!.GetType()==target && (Bytes)value==Bytes.One?255:0;
    }
    public static int EnumAstral()
    {
        int checks=0;
        if(Enum.TryParse<AstralState>("\U00010428",true,out var state) && state==(AstralState)1)checks|=1;
        if(Enum.TryParse(typeof(AstralState),"\U000104d8",true,out var value) && (AstralState)value! ==(AstralState)2)checks|=2;
        if(Enum.TryParse<AstralState>("\U0001e922",true,out state) && state==(AstralState)4)checks|=4;
        if(Enum.TryParse<AstralState>("\U000118c0",true,out state) && state==(AstralState)8)checks|=8;
        if(Enum.TryParse<AstralState>("\U00010cc0",true,out state) && state==(AstralState)16)checks|=16;
        if(Enum.TryParse<AstralState>("\U00010597",true,out state) && state==(AstralState)32)checks|=32;
        if(Enum.TryParse(typeof(AstralState),"\U00010428, \U0001e922",true,out value) && (AstralState)value! ==(AstralState)5 && !Enum.TryParse<AstralState>("\U00010428",false,out _))checks|=64;
        if(!Enum.TryParse<AstralState>("\ud801",true,out _) && !Enum.TryParse<AstralState>("\udc28",true,out _) && !Enum.TryParse<AstralState>("\U00010428\ud800",true,out _) && Enum.Parse<AstralState>("\U00010400",false)==(AstralState)1)checks|=128;
        return checks;
    }
    public static int MatrixTryByte()=>EnumTryMatrix(typeof(Bytes));
    public static int MatrixTrySByte()=>EnumTryMatrix(typeof(Small));
    public static int MatrixTryShort()=>EnumTryMatrix(typeof(ShortCode));
    public static int MatrixTryUShort()=>EnumTryMatrix(typeof(UShortCode));
    public static int MatrixTryInt()=>EnumTryMatrix(typeof(IntCode));
    public static int MatrixTryUInt()=>EnumTryMatrix(typeof(UIntCode));
    public static int MatrixTryLong()=>EnumTryMatrix(typeof(Signed));
    public static int MatrixTryULong()=>EnumTryMatrix(typeof(Wide));
    private static int EnumTryMatrix(Type target)
    {
        string?[] inputs={null,""," ","One","one","ONE","Zero","Minus","Max","Min","One, Zero","One,missing","1","-0","+1","-1","127","128","255","256","32767","32768","65535","65536","2147483647","2147483648","4294967295","4294967296","9223372036854775807","9223372036854775808","-9223372036854775808","18446744073709551615","18446744073709551616","1\0","1\u2003","\u20031\t","å","ſ","\ud800","1x"};
        int hash=17;
        foreach(string? text in inputs)for(int mode=0;mode<2;mode++){
            bool ok=Enum.TryParse(target,text,mode!=0,out object? value);
            hash=unchecked(hash*31+(ok?1:0));
            if(ok){hash=Mix(hash,((Enum)value!).ToString("D"));hash=unchecked(hash*31+(value.GetType()==target?1:0));}
            else hash=unchecked(hash*31+(value==null?1:0));
        }
        return hash;
    }
}
