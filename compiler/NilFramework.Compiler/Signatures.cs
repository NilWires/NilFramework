using System.Collections.Immutable;
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

internal sealed class Signatures(bool objects, int maxGenericTypes = 128, int pointerBits = 32) : ISignatureTypeProvider<CliType, object?>
{
    public CliType GetPrimitiveType(PrimitiveTypeCode code) => code switch
    {
        PrimitiveTypeCode.Int32 => CliType.Int32,
        PrimitiveTypeCode.Boolean => CliType.Boolean,
        PrimitiveTypeCode.Void => CliType.Void,
        PrimitiveTypeCode.Object when objects => CliType.Object,
        PrimitiveTypeCode.String when objects => CliType.String,
        PrimitiveTypeCode.Char when objects => CliType.Char,
        PrimitiveTypeCode.Byte when objects => CliType.Byte,
        PrimitiveTypeCode.UInt16 when objects => CliType.UInt16,
        PrimitiveTypeCode.UInt32 when objects => CliType.UInt32,
        PrimitiveTypeCode.Int64 when objects => CliType.Int64,
        PrimitiveTypeCode.UInt64 when objects => CliType.UInt64,
        PrimitiveTypeCode.Int16 when objects => CliType.Int16,
        PrimitiveTypeCode.SByte when objects => CliType.SByte,
        PrimitiveTypeCode.Single when objects => CliType.Single,
        PrimitiveTypeCode.Double when objects => CliType.Double,
        PrimitiveTypeCode.IntPtr when objects => CliType.Native(pointerBits),
        PrimitiveTypeCode.UIntPtr when objects => CliType.Native(pointerBits,true),
        _ => throw new CompilationException($"Type {code} is outside the active profile")
    };
    private static CliType Unsupported() => throw new CompilationException("Type is outside the active profile");
    public CliType GetArrayType(CliType elementType, ArrayShape shape) => Unsupported();
    public CliType GetByReferenceType(CliType elementType) => objects && !elementType.IsByRef && elementType != CliType.Void ? new(TypeKind.ByRef, Element:elementType) : Unsupported();
    public CliType GetFunctionPointerType(MethodSignature<CliType> signature) => Unsupported();
    private readonly Dictionary<string,CliType> constructed = [];
    internal CliType Construct(CliType genericType, IReadOnlyList<CliType> arguments)
    {
        if (arguments.Count == 0) return genericType;
        string key = genericType.Definition.GetHashCode() + ":" + string.Join(";",arguments.Select(t => t.ToString()));
        if (constructed.TryGetValue(key,out var result)) return result;
        if (constructed.Count >= maxGenericTypes) throw new CompilationException($"Generic type instance budget exceeded ({maxGenericTypes}) while constructing {genericType}; adjust --max-generic-types explicitly");
        result = genericType with { GenericArguments = arguments.ToArray(), Token = constructed.Count+1 }; constructed.Add(key,result); return result;
    }
    public CliType GetGenericInstantiation(CliType genericType, ImmutableArray<CliType> typeArguments) => objects ? Construct(genericType,typeArguments) : Unsupported();
    internal int ConstructedTypeCount => constructed.Count;
    public CliType GetGenericMethodParameter(object? context, int index) => objects && context is GenericContext c && index >= 0 && index < c.Methods.Length ? c.Methods[index] : Unsupported();
    public CliType GetGenericTypeParameter(object? context, int index) => objects && context is GenericContext c && index >= 0 && index < c.Types.Length ? c.Types[index] : Unsupported();
    public CliType GetModifiedType(CliType modifier, CliType unmodifiedType, bool required) => modifier.Kind==TypeKind.ReadOnlyModifier && unmodifiedType.IsByRef ? unmodifiedType with {ReadOnly=true} : Unsupported();
    public CliType GetPinnedType(CliType elementType) => Unsupported();
    public CliType GetPointerType(CliType elementType) => Unsupported();
    public CliType GetSZArrayType(CliType elementType) => objects && (elementType.IsReference || elementType.Kind == TypeKind.ValueType || elementType.IsInteger || elementType.IsFloat) ? new(TypeKind.Array, Element: elementType) : Unsupported();
    private readonly Dictionary<TypeDefinitionHandle,CliType> delegateTypes=[];
    private readonly HashSet<TypeDefinitionHandle> openDelegates=[];
    internal IEnumerable<CliType> DelegateInstances => delegateTypes.Where(p=>!openDelegates.Contains(p.Key)).Select(p=>p.Value).Concat(constructed.Values.Where(t=>t.Kind==TypeKind.Delegate));
    public CliType GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var definition=reader.GetTypeDefinition(handle);
        var parentHandle=definition.BaseType;
        if (objects && parentHandle.Kind==HandleKind.TypeReference) {
            var parent=reader.GetTypeReference((TypeReferenceHandle)parentHandle);
            if (reader.GetString(parent.Namespace)=="System") {
                if (reader.GetString(parent.Name)=="MulticastDelegate") {
                    if(reader.GetString(definition.Namespace)=="System.Device.Gpio" && reader.GetString(definition.Name)=="PinChangeEventHandler") return CliType.PinCallback;
                    if(delegateTypes.TryGetValue(handle,out var cached)) return cached;
                    if(definition.GetGenericParameters().Count!=0)openDelegates.Add(handle);
                    var invokeMethod=definition.GetMethods().Select(reader.GetMethodDefinition).Single(m => reader.GetString(m.Name)=="Invoke");
                    var blob=reader.GetBlobReader(invokeMethod.Signature); var header=blob.ReadSignatureHeader();
                    if(header.IsGeneric) return Unsupported();
                    int arity=blob.ReadCompressedInteger();
                    // Validate the Invoke signature only after closing generic arguments.
                    var result=new CliType(TypeKind.Delegate,handle,Token:arity); delegateTypes.Add(handle,result);
                    return result;
                }
                if (reader.GetString(parent.Name)=="Enum") {
                    var fields=definition.GetFields().Select(reader.GetFieldDefinition).Where(f => reader.GetString(f.Name)=="value__").ToArray();
                    if(fields.Length!=1) return Unsupported();
                    var underlying=fields[0].DecodeSignature(this,null);
                    return underlying.IsInteger && underlying.Kind is not (TypeKind.Boolean or TypeKind.Char) ? underlying with { Token=-1000-System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(handle) } : Unsupported();
                }
            }
        }
        return objects ? new(rawTypeKind == (byte)SignatureTypeKind.ValueType ? TypeKind.ValueType : TypeKind.Reference,handle) : Unsupported();
    }
    public CliType GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeReference(handle);
        string ns = reader.GetString(type.Namespace), name = reader.GetString(type.Name);
        if(rawTypeKind==0 && (ns=="System.Runtime.InteropServices" && name=="InAttribute" || ns=="System.Runtime.CompilerServices" && name=="IsReadOnlyAttribute")) return new(TypeKind.ReadOnlyModifier);
        if (objects && NilFramework.Experiments.DotNetTypeSystem.ResolverContext.IsProfileContract(ns, name))
            foreach (var local in reader.TypeDefinitions) {
                var definition = reader.GetTypeDefinition(local);
                if (NilFramework.Experiments.DotNetTypeSystem.ResolverContext.ProfileContractName(reader.GetString(definition.Namespace),reader.GetString(definition.Name)) == ns+"."+name) {
                    bool value=definition.BaseType.Kind==HandleKind.TypeReference && reader.GetString(reader.GetTypeReference((TypeReferenceHandle)definition.BaseType).Name)=="ValueType" && reader.GetString(reader.GetTypeReference((TypeReferenceHandle)definition.BaseType).Namespace)=="System";
                    return GetTypeFromDefinition(reader, local, value?(byte)SignatureTypeKind.ValueType:rawTypeKind);
                }
            }
        CliType Outside() => throw new CompilationException($"External type {reader.GetString(type.Namespace)}.{reader.GetString(type.Name)} is outside the active profile");
        if (!objects || reader.GetString(type.Namespace) != "System") return Outside();
        if (ExceptionTypes.Resolve(reader.GetString(type.Name)) is { } exception) return exception;
        return reader.GetString(type.Name) switch {
            "IntPtr"=>CliType.Native(pointerBits), "UIntPtr"=>CliType.Native(pointerBits,true), "Int64" => CliType.Int64, "UInt64" => CliType.UInt64, "Int16" => CliType.Int16, "SByte" => CliType.SByte, "Single" => CliType.Single, "Double" => CliType.Double,
            "Action"=>CliType.Action, "EventArgs"=>CliType.Object, "Delegate"=>CliType.Object,
            "Object" => CliType.Object, "String" => CliType.String, "Int32" => CliType.Int32, "IDisposable" => CliType.Disposable,
            "ValueType" => CliType.ValueTypeBase, "Enum" => CliType.EnumBase, "Array" => CliType.ArrayBase, "RuntimeFieldHandle" => CliType.DataHandle,
            "UInt16" => CliType.UInt16, "UInt32" => CliType.UInt32, "Char" => CliType.Char, "Byte" => CliType.Byte, "Boolean" => CliType.Boolean,
            _ => Outside()
        };
    }
    public CliType GetTypeFromSpecification(MetadataReader reader, object? context, TypeSpecificationHandle handle, byte rawTypeKind) =>
        objects ? reader.GetTypeSpecification(handle).DecodeSignature(this, context) : Unsupported();
}
