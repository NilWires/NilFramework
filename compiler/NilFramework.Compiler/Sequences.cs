using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

internal sealed record RuntimeIntrinsic(string Runtime, CliType[] Arguments, CliType Result, bool Receiver = false, bool Constructor = false, string Special = "", int ExceptionKind = 0, bool NullableResult = false);

public sealed partial class AotCompiler
{
    private readonly Dictionary<CliType, string> arrays = [];
    private readonly Dictionary<string, string> literals = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (string Symbol, byte[] Bytes)> blobs = [];

    internal CliType DataToken(Instruction ins)
    {
        if (!objects) throw new CompilationException("Data handles require the object profile");
        var h = MetadataTokens.EntityHandle(ins.Operand);
        if(h.Kind is HandleKind.TypeDefinition or HandleKind.TypeReference or HandleKind.TypeSpecification)return TypeTokenFactory(ins).Factory.Signature.ReturnType;
        if (h.Kind != HandleKind.FieldDefinition) throw new CompilationException("Only type and RVA field tokens are supported");
        if (!blobs.ContainsKey(ins.Operand))
        {
            var field = metadata.GetFieldDefinition((FieldDefinitionHandle)h);
            var signature = metadata.GetBlobReader(field.Signature);
            if (signature.ReadByte() != 0x06) throw new CompilationException("Invalid RVA field signature");
            int code = signature.ReadByte();
            int size;
            if (code == 0x11)
            {
                int coded = signature.ReadCompressedInteger();
                if ((coded & 3) != 0) throw new CompilationException("Unsupported RVA initializer type");
                size = metadata.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(coded >> 2)).GetLayout().Size;
            }
            else size = code switch { 0x02 or 0x04 or 0x05 => 1, 0x03 or 0x06 or 0x07 => 2, 0x08 or 0x09 or 0x0c => 4, 0x0a or 0x0b or 0x0d => 8, _ => 0 };
            if (signature.RemainingBytes != 0) throw new CompilationException("Unsupported RVA initializer signature");
            int rva = field.GetRelativeVirtualAddress();
            if (rva == 0 || size <= 0 || size > 1048576) throw new CompilationException("Invalid or oversized RVA initializer");
            blobs.Add(ins.Operand, ("ha_blob_" + blobs.Count, pe.GetSectionData(rva).GetContent(0, size).ToArray()));
        }
        return new(TypeKind.DataHandle, Token: ins.Operand);
    }

    internal CliType TokenType(Instruction ins)
    {
        var h = MetadataTokens.EntityHandle(ins.Operand);
        if (h.Kind == HandleKind.TypeDefinition)
        {
            var type = metadata.GetTypeDefinition((TypeDefinitionHandle)h);
            if (type.GetGenericParameters().Count != 0) throw new CompilationException("Open generic array element unsupported");
            if (type.BaseType.Kind == HandleKind.TypeReference)
            {
                var parent = metadata.GetTypeReference((TypeReferenceHandle)type.BaseType);
                if (metadata.GetString(parent.Namespace) == "System" && metadata.GetString(parent.Name) is "ValueType" or "Enum")
                    return DefinedType((TypeDefinitionHandle)h);
            }
        }
        return h.Kind switch {
            HandleKind.TypeDefinition => DefinedType((TypeDefinitionHandle)h),
            HandleKind.TypeReference => signatures.GetTypeFromReference(metadata, (TypeReferenceHandle)h, (byte)SignatureTypeKind.Class),
            HandleKind.TypeSpecification => metadata.GetTypeSpecification((TypeSpecificationHandle)h).DecodeSignature(signatures, activeMethod?.Generic),
            _ => throw new CompilationException($"Invalid type token at IL_{ins.Offset:x4}")
        };
    }
    internal CliType NewArrayType(Instruction ins)
    {
        if (!objects) throw new CompilationException("Arrays require the object profile");
        var element = TokenType(ins);
        if (IsByRefLike(element)) throw new CompilationException("Ref-like values cannot be array elements");
        if (element.Kind == TypeKind.ValueType) Layout(element);
        var type = signatures.GetSZArrayType(element);
        if (!arrays.ContainsKey(type)) arrays.Add(type, "ha_array_" + arrays.Count);
        return type;
    }
    internal string Literal(Instruction ins) => metadata.GetUserString(MetadataTokens.UserStringHandle(ins.Operand & 0xffffff));
    private void RememberLiteral(string text) { if (!literals.ContainsKey(text)) literals.Add(text, "ha_literal_" + literals.Count); }
    private RuntimeIntrinsic BooleanString(){
        RememberLiteral("True");RememberLiteral("False");
        return new("ha_string_literal",[new(TypeKind.ByRef,Element:CliType.Boolean,ReadOnly:true)],CliType.String,true,Special:"bool_string");
    }
    internal bool IsStringEmpty(Instruction ins)
    {
        var h = MetadataTokens.EntityHandle(ins.Operand);
        if (!objects || h.Kind != HandleKind.MemberReference) return false;
        var m = metadata.GetMemberReference((MemberReferenceHandle)h);
        return IsStringType(m.Parent) && metadata.GetString(m.Name) == "Empty" && m.DecodeFieldSignature(signatures, null) == CliType.String;
    }
    private bool IsStringType(EntityHandle h) => h.Kind == HandleKind.TypeReference &&
        metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)h).Namespace) == "System" &&
        metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)h).Name) == "String";

    internal RuntimeIntrinsic? Intrinsic(Instruction ins)
    {
        if (!objects) return null;
        if(StringAlgorithmIntrinsic(ins) is {} stringAlgorithm)return stringAlgorithm;
        if(FloatingIntrinsic(ins) is {} floating)return floating;
        if(IntegerFormatIntrinsic(ins) is {} integerFormat)return integerFormat;
        if(PrimitiveComparisonIntrinsic(ins) is {} primitiveComparison)return primitiveComparison;
        if(InterlockedIntrinsic(ins) is {} interlocked)return interlocked;
        if(WeakReferenceIntrinsic(ins) is {} weakReference)return weakReference;
        if(RuntimeTypeIntrinsic(ins) is {} runtimeType)return runtimeType;
        if(RuntimeEnumMetadataIntrinsic(ins) is {} runtimeEnum)return runtimeEnum;
        if(NativeIntegerIntrinsic(ins) is {} nativeInteger)return nativeInteger;
        if(ArrayListKnownTypeIntrinsic(ins) is {} knownArray)return knownArray;
        if(MemberwiseCloneIntrinsic(ins) is {} clone)return clone;
        if(ObjectTypeIntrinsic(ins) is {} objectType)return objectType;
        if(ConstrainedObjectIntrinsic(ins) is {} constrainedObject)return constrainedObject;
        if(ObjectEnumComparisonIntrinsic(ins) is {} enumComparison)return enumComparison;
        if(UnicodeCaseIntrinsic(ins) is { } casing) return casing;
        if(EnumHasFlagIntrinsic(ins) is { } flag) return flag;
        if(ArrayAssignmentIntrinsic(ins) is { } assignment) return assignment;
        if(ArrayConversionIntrinsic(ins) is { } conversion) return conversion;
        if (NullableCompareIntrinsic(ins) is { } nullableCompare) return nullableCompare;
        if (EnumTextIntrinsic(ins) is { } enumIntrinsic) return enumIntrinsic;
        if (TypeTraitIntrinsic(ins) is { } trait) return trait;
        if (ConstrainedDisposalReceiver(activeMethod, ins) != null) return null;
        if (ins.Op == OpCodes.Newobj && IsObjectConstructor(ins)) return new("ha_alloc", [], CliType.Object, Constructor: true, Special: "object");
        var h = MetadataTokens.EntityHandle(ins.Operand);
        if(ins.Op==OpCodes.Call && h.Kind==HandleKind.MethodDefinition && NumericBitcastDefinition((MethodDefinitionHandle)h) is {} bitcast)return bitcast;
        if (GcIntrinsic(ins,h) is { } collection) return collection;
        if (CallbackIntrinsic(ins,h) is { } nativeCallback) return nativeCallback;
        if (DelegateIntrinsic(ins,h) is { } callback) return callback;
        if (h.Kind != HandleKind.MemberReference) return null;
        var m = metadata.GetMemberReference((MemberReferenceHandle)h);
        if (ObjectEqualityIntrinsic(m, ins.Op == OpCodes.Call) is { } equality) return equality;
        if (NumericIntrinsic(m) is { } numeric) return numeric;
        if (DisposalIntrinsic(m) is { } disposal) return disposal;
        if (ExceptionIntrinsic(m,ins.Op==OpCodes.Call) is { } exception) {
            if (exception.Constructor && ins.Op == OpCodes.Call) return exception with { Runtime = "ha_exception_init", Arguments = new[] { CliType.Exception }.Concat(exception.Arguments).ToArray(), Result = CliType.Void, Constructor = false, Special = exception.Special + "_init" };
            return exception;
        }
        if (m.Parent.Kind == HandleKind.TypeReference)
        {
            var owner = metadata.GetTypeReference((TypeReferenceHandle)m.Parent);
            if (metadata.GetString(owner.Namespace) == "System.Runtime.CompilerServices" && metadata.GetString(owner.Name) == "RuntimeHelpers" && metadata.GetString(m.Name) == "InitializeArray")
            {
                var init = m.DecodeMethodSignature(signatures, null);
                if (!init.Header.IsInstance && init.ReturnType == CliType.Void && init.ParameterTypes.SequenceEqual(new[] { CliType.ArrayBase, CliType.DataHandle }))
                    return new("ha_array_initialize", [CliType.ArrayBase,CliType.DataHandle], CliType.Void, Special: "initialize");
            }
        }
        if (m.Parent.Kind == HandleKind.TypeReference) {
            var owner = metadata.GetTypeReference((TypeReferenceHandle)m.Parent);
            if (metadata.GetString(owner.Namespace)=="System" && metadata.GetString(owner.Name)=="Array") {
                var sig=m.DecodeMethodSignature(signatures,null); var parameters=sig.ParameterTypes.ToArray();
                if(sig.Header.IsInstance && parameters.Length==0 && sig.ReturnType==CliType.Int32 && metadata.GetString(m.Name)=="get_Length")
                    return new("ha_sequence_length",[CliType.ArrayBase],CliType.Int32,Receiver:true);
                if(sig.Header.IsInstance && sig.GenericParameterCount==0 && parameters.SequenceEqual(new[]{CliType.Int32}) && sig.ReturnType==CliType.Object && metadata.GetString(m.Name)=="GetValue")
                    return new(ArrayGetValueRuntime(),[CliType.ArrayBase,CliType.Int32],CliType.Object,Receiver:true,NullableResult:true);
                if(sig.Header.IsInstance && sig.GenericParameterCount==0 && parameters.SequenceEqual(new[]{CliType.Object,CliType.Int32}) && sig.ReturnType==CliType.Void && metadata.GetString(m.Name)=="SetValue")
                    return new(ArraySetValueRuntime(),[CliType.ArrayBase,CliType.Object,CliType.Int32],CliType.Void,Receiver:true);
                if(sig.Header.IsInstance && sig.GenericParameterCount==0) {
                    string shapeName=metadata.GetString(m.Name);bool dimension=shapeName is "GetLength" or "GetLongLength" or "GetLowerBound" or "GetUpperBound";
                    var result=shapeName is "get_LongLength" or "GetLongLength"?CliType.Int64:CliType.Int32;
                    if((dimension || shapeName is "get_Rank" or "get_LongLength") && sig.ReturnType==result && parameters.SequenceEqual(dimension?new[]{CliType.Int32}:Array.Empty<CliType>()))
                        return new(ArrayShapeRuntime(shapeName),new[]{CliType.ArrayBase}.Concat(parameters).ToArray(),result,Receiver:true,Special:"array_shape");
                }
                if(sig.ReturnType==CliType.Void && metadata.GetString(m.Name)=="Clear" && !sig.Header.IsInstance && parameters.SequenceEqual(new[]{CliType.ArrayBase,CliType.Int32,CliType.Int32}))
                    return new(ArrayClearRuntime(),parameters,CliType.Void);
                if (sig.ReturnType==CliType.Void && metadata.GetString(m.Name)=="Copy" && !sig.Header.IsInstance) {
                    if (parameters.SequenceEqual(new[] {CliType.ArrayBase,CliType.ArrayBase,CliType.Int32}))
                        return new(ArrayCopyRuntime(),parameters,CliType.Void,Special:"arraycopy3");
                    if (parameters.SequenceEqual(new[] {CliType.ArrayBase,CliType.Int32,CliType.ArrayBase,CliType.Int32,CliType.Int32}))
                        return new(ArrayCopyRuntime(),parameters,CliType.Void,Special:"arraycopy5");
                }
                if (sig.ReturnType==CliType.Void && metadata.GetString(m.Name)=="CopyTo" && sig.Header.IsInstance && parameters.SequenceEqual(new[] {CliType.ArrayBase,CliType.Int32}))
                    return new(ArrayCopyRuntime(),[CliType.ArrayBase,CliType.ArrayBase,CliType.Int32],CliType.Void,true,Special:"arraycopyto");
            }
        }
        if (m.Parent.Kind==HandleKind.TypeReference) {
            var owner=metadata.GetTypeReference((TypeReferenceHandle)m.Parent);
            if(metadata.GetString(owner.Namespace)=="System" && metadata.GetString(owner.Name)=="Boolean" && metadata.GetString(m.Name)=="ToString") {
                var sig=m.DecodeMethodSignature(signatures,null);
                if(sig.Header.IsInstance && sig.ParameterTypes.Length==0 && sig.ReturnType==CliType.String)return BooleanString();
            }
            if(metadata.GetString(owner.Namespace)=="System" && metadata.GetString(owner.Name)=="Char" && metadata.GetString(m.Name)=="ToString") {
                var sig=m.DecodeMethodSignature(signatures,null);
                if(sig.GenericParameterCount==0 && sig.ReturnType==CliType.String) {
                    if(sig.Header.IsInstance && sig.ParameterTypes.Length==0)
                        return new("ha_string_repeat",[new(TypeKind.ByRef,Element:CliType.Char,ReadOnly:true)],CliType.String,true,Special:"char_string");
                    if(!sig.Header.IsInstance && sig.ParameterTypes.SequenceEqual(new[]{CliType.Char}))
                        return new("ha_string_repeat",[CliType.Char],CliType.String,Special:"char_string_value");
                }
            }
            if (metadata.GetString(owner.Namespace)=="System" && metadata.GetString(owner.Name) is "Byte" or "SByte" or "Int16" or "UInt16" or "UInt32" or "Int32" or "Int64" or "UInt64" && metadata.GetString(m.Name)=="ToString") {
                var sig=m.DecodeMethodSignature(signatures,null);
                if (sig.Header.IsInstance && sig.ParameterTypes.Length==0 && sig.ReturnType==CliType.String)
                    {
                    string numericName=metadata.GetString(owner.Name);
                    var number=numericName switch {"Byte"=>CliType.Byte,"SByte"=>CliType.SByte,"Int16"=>CliType.Int16,"UInt16"=>CliType.UInt16,"UInt32"=>CliType.UInt32,"Int32"=>CliType.Int32,"Int64"=>CliType.Int64,_=>CliType.UInt64};
                    return new(numericName=="Int64" ? "ha_int64_string" : numericName is "UInt32" or "UInt64" ? "ha_uint64_string" : "ha_int32_string",[new(TypeKind.ByRef,Element:number,ReadOnly:true)],CliType.String,true,Special:"integer_string");
                }
            }
        }
        if (!IsStringType(m.Parent)) return null;
        var signature = m.DecodeMethodSignature(signatures, null);
        string name = metadata.GetString(m.Name);
        var p = signature.ParameterTypes.ToArray();
        bool instance = signature.Header.IsInstance;
        bool Args(params CliType[] types) => p.SequenceEqual(types);
        var s = CliType.String; var i = CliType.Int32;
        if (instance && name == "get_Length" && Args() && signature.ReturnType == i) return new("ha_sequence_length", [s], i, true);
        if (instance && name == "get_Chars" && Args(i) && signature.ReturnType == CliType.Char) return new("ha_string_char", [s,i], CliType.Char, true);
        if (instance && name == "Substring" && Args(i) && signature.ReturnType == s) return new("ha_string_substring", [s,i], s, true, Special: "substring1");
        if (instance && name == "Substring" && Args(i,i) && signature.ReturnType == s) return new("ha_string_substring", [s,i,i], s, true);
        var chars = new CliType(TypeKind.Array, Element: CliType.Char);
        if (instance && name == "ToCharArray" && Args() && signature.ReturnType == chars) return new("ha_string_to_array", [s], chars, true, Special: "tochars0");
        if (instance && name == "ToCharArray" && Args(i,i) && signature.ReturnType == chars) return new("ha_string_to_array", [s,i,i], chars, true);
        if (!instance && name == "Concat" && p.Length is >= 2 and <= 4 && p.All(t => t == s) && signature.ReturnType == s) return new("ha_string_concat" + p.Length, p, s);
        if (!instance && name == "Concat" && Args(new CliType(TypeKind.Array, Element: s)) && signature.ReturnType == s) return new(StringArrayConcatRuntime(), p, s);
        if (!instance && name == "IsNullOrEmpty" && Args(s) && signature.ReturnType == CliType.Boolean) return new("ha_string_is_null_or_empty", p, CliType.Boolean);
        if (!instance && name is "op_Equality" or "op_Inequality" or "Equals" && Args(s,s) && signature.ReturnType == CliType.Boolean) return new("ha_string_equals", p, CliType.Boolean, Special: name == "op_Inequality" ? "invert" : "");
        if (instance && name == "Equals" && Args(s) && signature.ReturnType == CliType.Boolean) return new("ha_string_equals", [s,s], CliType.Boolean, true);
        if (instance && name == "Equals" && Args(CliType.Object) && signature.ReturnType == CliType.Boolean) { needsObjectEquality=true;return new("ha_object_equals_instance",[s,CliType.Object],CliType.Boolean,true,Special:"object_equality"); }
        if (instance && name == ".ctor" && signature.ReturnType == CliType.Void && Args(CliType.Char,i)) return new("ha_string_repeat", p, s, Constructor: true);
        if (instance && name == ".ctor" && signature.ReturnType == CliType.Void && Args(chars)) return new("ha_string_from_array", p, s, Constructor: true);
        if (instance && name == ".ctor" && signature.ReturnType == CliType.Void && Args(chars,i,i)) return new("ha_string_from_chars", p, s, Constructor: true);
        return null;
    }

    internal static CliType ArrayElement(CliType array, Instruction ins)
    {
        if (array.Kind != TypeKind.Array || array.Element == null) throw new CompilationException($"Typed array required at IL_{ins.Offset:x4}");
        return array.Element;
    }
    internal static bool ElementOpcodeMatches(string name, CliType element) => ElementStorageOpcodeMatches(name,element.IsEnum ? new CliType(element.Kind) : element);
    private static bool ElementStorageOpcodeMatches(string name, CliType element) => name switch {
        "ldelem.i" or "stelem.i" => element.IsNativeInteger,
        "ldelem.i8" => element.Kind is TypeKind.Int64 or TypeKind.UInt64,
        "stelem.i8" => element.Kind is TypeKind.Int64 or TypeKind.UInt64,
        "ldelem.r4" or "stelem.r4" => element==CliType.Single,
        "ldelem.r8" or "stelem.r8" => element==CliType.Double,
        "ldelem.i1" => element==CliType.SByte,
        "ldelem.i2" => element==CliType.Int16,
        "ldelem.i4" or "ldelem.u4" or "stelem.i4" => element == CliType.Int32 || element == CliType.UInt32,
        "ldelem.u1" or "stelem.i1" => element == CliType.Byte || element == CliType.SByte || element == CliType.Boolean,
        "ldelem.u2" or "stelem.i2" => element == CliType.Char || element == CliType.UInt16 || element == CliType.Int16,
        "ldelem.ref" or "stelem.ref" => element.IsReference,
        "ldelem" or "stelem" => true,
        _ => false
    };

    private int StorageAlignment(CliType type) => type.IsReference ? pointerBits/8 : type.Kind==TypeKind.ValueType ? Layout(type).Fields.Select(f => StorageAlignment(f.Type)).DefaultIfEmpty(1).Max() : ElementBytes(type);
    private int ArrayHeaderBytes(CliType element) { int alignment=StorageAlignment(element), header=pointerBits/8+8; return (header+alignment-1)/alignment*alignment; }
    private int ElementBytes(CliType type) => type.IsReference ? pointerBits / 8 : type.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean ? 1 : type.Kind is TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16 ? 2 : type.Bits/8;
    private string ElementStorage(CliType type) => type.Kind==TypeKind.ValueType || type.IsFloat ? type.Llvm : type.IsReference ? "ptr" : "i"+(ElementBytes(type)*8);
    private string ElementSize(CliType type) => type.Kind==TypeKind.ValueType ? $"ptrtoint (ptr getelementptr ({type.Llvm}, ptr null, i32 1) to i32)" : ElementBytes(type).ToString();
    private void EmitSequenceGlobals(StringBuilder output)
    {
        output.AppendLine("%ha_sequence = type { ptr, i32, i32 }");
        output.AppendLine("declare ptr @ha_array_new(ptr, ptr, i32)\ndeclare ptr @ha_array_at(ptr, ptr, i32, i32, i32)\ndeclare i32 @ha_sequence_length(ptr, ptr)");
        output.AppendLine("declare i32 @ha_array_initialize(ptr, ptr, ptr, i32)\ndeclare void @ha_array_copy(ptr, ptr, i32, ptr, i32, i32)");
        output.AppendLine("declare ptr @ha_int64_string(ptr, i64)\ndeclare ptr @ha_uint64_string(ptr, i64)\ndeclare ptr @ha_int32_string(ptr, i32)\ndeclare ptr @ha_string_literal(ptr, ptr, i32)\ndeclare ptr @ha_string_repeat(ptr, i32, i32)\ndeclare ptr @ha_string_from_array(ptr, ptr)");
        output.AppendLine("declare ptr @ha_string_from_chars(ptr, ptr, i32, i32)\ndeclare ptr @ha_string_to_array(ptr, ptr, i32, i32)");
        output.AppendLine("declare ptr @ha_string_concat2(ptr, ptr, ptr)\ndeclare ptr @ha_string_concat3(ptr, ptr, ptr, ptr)\ndeclare ptr @ha_string_concat4(ptr, ptr, ptr, ptr, ptr)");
        output.AppendLine("declare ptr @ha_string_substring(ptr, ptr, i32, i32)\ndeclare i32 @ha_string_char(ptr, ptr, i32)\ndeclare i32 @ha_string_equals(ptr, ptr, ptr)\ndeclare i32 @ha_string_is_null_or_empty(ptr, ptr)");
        foreach (var pair in arrays)
        {
            var element = pair.Key.Element!;
            var refs=element.Kind==TypeKind.ValueType ? ReferencePaths(Layout(element)).ToArray() : [];
            if (refs.Length!=0) output.AppendLine($"@{pair.Value}_refs = private constant [{refs.Length} x i32] [{string.Join(", ",refs.Select(path => $"i32 ptrtoint (ptr getelementptr ({element.Llvm}, ptr null, i32 0, {string.Join(", ",path.Select(i => "i32 "+i))}) to i32)"))}]");
            output.AppendLine($"@{pair.Value} = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 {ArrayHeaderBytes(element)}, i32 {refs.Length}, ptr {(refs.Length==0 ? "null" : "@"+pair.Value+"_refs")}, i32 {(element.Kind==TypeKind.ValueType ? 5 : element.IsReference ? 2 : 1)}, i32 {ElementSize(element)}, ptr null }}");
        }
        foreach (var pair in literals)
            output.AppendLine(pair.Key.Length == 0 ? $"@{pair.Value} = private constant [1 x i16] zeroinitializer" : $"@{pair.Value} = private constant [{pair.Key.Length} x i16] [{string.Join(", ", pair.Key.Select(c => $"i16 {(int)c}"))}]");
        foreach (var blob in blobs.Values)
            output.AppendLine($"@{blob.Symbol} = private constant [{blob.Bytes.Length} x i8] [{string.Join(", ", blob.Bytes.Select(b => $"i8 {b}"))}]");
    }
}
