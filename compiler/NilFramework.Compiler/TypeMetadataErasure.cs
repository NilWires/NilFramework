using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool HasOwnedEventArgs()=>metadata.TypeDefinitions.Any(h=>TypeName(h)=="System.EventArgs");
    private sealed class ErasedAliasScanner:ISignatureTypeProvider<bool,object?>
    {
        public bool GetPrimitiveType(PrimitiveTypeCode code)=>false;
        public bool GetTypeFromDefinition(MetadataReader reader,TypeDefinitionHandle handle,byte kind)=>false;
        public bool GetTypeFromReference(MetadataReader reader,TypeReferenceHandle handle,byte kind){var type=reader.GetTypeReference(handle);return reader.GetString(type.Namespace)=="System" && (reader.GetString(type.Name)=="Delegate" || reader.GetString(type.Name)=="EventArgs" && !reader.TypeDefinitions.Any(h=>{var own=reader.GetTypeDefinition(h);return reader.GetString(own.Namespace)=="System" && reader.GetString(own.Name)=="EventArgs";}));}
        public bool GetTypeFromSpecification(MetadataReader reader,object? context,TypeSpecificationHandle handle,byte kind)=>reader.GetTypeSpecification(handle).DecodeSignature(this,context);
        public bool GetGenericInstantiation(bool type,ImmutableArray<bool> args)=>type || args.Any(value=>value);
        public bool GetGenericMethodParameter(object? context,int index)=>false;
        public bool GetGenericTypeParameter(object? context,int index)=>false;
        public bool GetArrayType(bool element,ArrayShape shape)=>element;
        public bool GetSZArrayType(bool element)=>element;
        public bool GetByReferenceType(bool element)=>element;
        public bool GetPointerType(bool element)=>element;
        public bool GetPinnedType(bool element)=>element;
        public bool GetModifiedType(bool modifier,bool element,bool required)=>modifier || element;
        public bool GetFunctionPointerType(MethodSignature<bool> signature)=>signature.ReturnType || signature.ParameterTypes.Any(value=>value);
    }
    private void ValidateTypeTokenOrigin(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind==HandleKind.TypeSpecification && metadata.GetTypeSpecification((TypeSpecificationHandle)token).DecodeSignature(new ErasedAliasScanner(),null))throw new CompilationException("Erased builtin type arguments have no bounded metadata identity");
    }
}
