using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

internal enum TypeKind { Void, Int32, Boolean, Byte, Char, Reference, Null, Array, String, ArrayBase, DataHandle, Exception, ByRef, ValueType, Boxed, UInt16, UInt32, Int64, UInt64, Int16, SByte, Single, Double, Delegate, MethodHandle, EnumBase, ReadOnlyModifier, NativeInt, NativeUInt, ValueTypeBase }
internal sealed record CliType(TypeKind Kind, TypeDefinitionHandle Definition = default, CliType? Element = null, int Token = 0, CliType[]? GenericArguments = null, bool ReadOnly = false, bool Controlled = false)
{
    public static CliType Native(int bits,bool unsigned=false)=>new(unsigned?TypeKind.NativeUInt:TypeKind.NativeInt,Token:bits);
    public bool IsNativeInteger=>Kind is TypeKind.NativeInt or TypeKind.NativeUInt;
    public static readonly CliType Action = new(TypeKind.Delegate,Token:0);
    public static readonly CliType PinCallback = new(TypeKind.Delegate,Token:2);
    public static readonly CliType EnumBase = new(TypeKind.EnumBase);
    public static readonly CliType ValueTypeBase = new(TypeKind.ValueTypeBase);
    public static readonly CliType MethodHandle = new(TypeKind.MethodHandle);
    public static readonly CliType Void = new(TypeKind.Void);
    public static readonly CliType UInt64 = new(TypeKind.UInt64);
    public static readonly CliType Int16 = new(TypeKind.Int16);
    public static readonly CliType SByte = new(TypeKind.SByte);
    public static readonly CliType Single = new(TypeKind.Single);
    public static readonly CliType Double = new(TypeKind.Double);
    public static readonly CliType Int64 = new(TypeKind.Int64);
    public static readonly CliType Int32 = new(TypeKind.Int32);
    public static readonly CliType Boolean = new(TypeKind.Boolean);
    public static readonly CliType Byte = new(TypeKind.Byte);
    public static readonly CliType UInt16 = new(TypeKind.UInt16);
    public static readonly CliType UInt32 = new(TypeKind.UInt32);
    public static readonly CliType Char = new(TypeKind.Char);
    public static readonly CliType String = new(TypeKind.String);
    public static readonly CliType ArrayBase = new(TypeKind.ArrayBase);
    public static readonly CliType DataHandle = new(TypeKind.DataHandle);
    public static readonly CliType Object = new(TypeKind.Reference);
    public static readonly CliType Disposable = new(TypeKind.Reference, Token:-100);
    public static readonly CliType Exception = new(TypeKind.Exception, Token: 1);
    public static readonly CliType Null = new(TypeKind.Null);
    public override string ToString() => (ReadOnly?"readonly ":"")+$"{Kind}:{MetadataTokens.GetRowNumber(Definition)}:{Token}" + (Element == null ? "" : "&" + Element) + (GenericArguments == null ? "" : "<" + string.Join(",",GenericArguments.Select(t => t.ToString())) + ">");
    public bool IsReference => Kind is TypeKind.Reference or TypeKind.Null or TypeKind.Array or TypeKind.String or TypeKind.ArrayBase or TypeKind.Exception or TypeKind.Boxed or TypeKind.Delegate or TypeKind.EnumBase or TypeKind.ValueTypeBase;
    public bool IsEnum => IsInteger && Token < -1000;
    public TypeDefinitionHandle EnumDefinition => IsEnum ? MetadataTokens.TypeDefinitionHandle(-Token-1000) : default;
    public CliType StackType => IsEnum ? new CliType(Kind).StackType : Kind is TypeKind.Boolean or TypeKind.Byte or TypeKind.Char or TypeKind.UInt16 or TypeKind.UInt32 or TypeKind.Int16 or TypeKind.SByte ? Int32 : Kind==TypeKind.UInt64 ? Int64 : Kind==TypeKind.NativeUInt ? Native(Token) : this;
    public bool IsFloat => Kind is TypeKind.Single or TypeKind.Double;
    public bool IsInteger => IsNativeInteger || Kind is TypeKind.Int32 or TypeKind.UInt32 or TypeKind.Int64 or TypeKind.UInt64 or TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Byte or TypeKind.SByte or TypeKind.Char or TypeKind.Boolean;
    public int Bits => IsNativeInteger?Token:Kind is TypeKind.Int64 or TypeKind.UInt64 or TypeKind.Double ? 64 : 32;
    public string Zero => Kind is TypeKind.ValueType or TypeKind.ByRef ? "zeroinitializer" : IsReference ? "null" : IsFloat ? "0.000000e+00" : "0";
    public string StackPrefix => Kind==TypeKind.MethodHandle ? "t" : IsByRef ? "b" : IsReference ? "p" : Kind==TypeKind.Single ? "f" : Kind==TypeKind.Double ? "d" : Bits==64 ? "w" : "s";
    public bool IsByRef => Kind == TypeKind.ByRef;
    public string Symbol => "ha_t_" + MetadataTokens.GetRowNumber(Definition) + (GenericArguments == null ? "" : "_g" + Token);
    public string Llvm => Kind == TypeKind.ValueType ? "%" + Symbol : IsByRef ? "{ ptr, ptr }" : IsReference || Kind==TypeKind.MethodHandle ? "ptr" : Kind == TypeKind.Void ? "void" : (Kind is TypeKind.Int64 or TypeKind.UInt64 || IsNativeInteger && Bits==64) ? "i64" : Kind==TypeKind.Single ? "float" : Kind==TypeKind.Double ? "double" : "i32";
    public bool Accepts(CliType value) => StackType == value.StackType || (Kind==TypeKind.MethodHandle && value.Kind==TypeKind.MethodHandle) || (IsByRef && value.IsByRef && Element == value.Element && (!value.ReadOnly || ReadOnly)) || (Kind == TypeKind.Exception && value.Kind == TypeKind.Exception && ExceptionTypes.Assignable(Token, value.Token)) || (this == DataHandle && value.Kind == TypeKind.DataHandle) || (this == ArrayBase && value.Kind == TypeKind.Array) ||
        (IsReference && value.IsReference && (value.Kind == TypeKind.Null || this == Object));
}
internal sealed record FieldModel(FieldDefinitionHandle Handle, string Name, CliType Type, int Index, ClassLayout Owner);
internal sealed class ClassLayout(CliType type, string name)
{
    public CliType Type { get; } = type;
    public TypeDefinitionHandle Handle => Type.Definition;
    public string Name { get; } = name;
    public string Symbol => Type.Symbol;
    public List<FieldModel> Fields { get; } = [];
    public CliType? Base { get; set; }
    public bool Interface { get; set; }
    public bool ValueType { get; set; }
}
internal sealed record MethodModel(MethodDefinitionHandle Handle, string Name, string Symbol,
    MethodSignature<CliType> Signature, CliType[] Arguments, bool Native, bool IsStatic,
    bool IsConstructor, List<Instruction> Instructions, CliType[] Locals, int MaxStack, ExceptionRegion[] Regions,
    MethodDefinitionHandle Identity, GenericContext Generic, bool Marshalled = false);
internal sealed record GenericContext(CliType[] Types, CliType[] Methods)
{
    public static readonly GenericContext Empty = new([],[]);
    public string Key => string.Join(";",Types.Select(t => t.ToString())) + "|" + string.Join(";",Methods.Select(t => t.ToString()));
}
internal sealed record VerifiedBody(Dictionary<int, CliType[]> Inputs);
