using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private MethodModel? ResolveEnumAlgorithm(Instruction instruction,MethodModel caller)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MethodSpecification)return null;
        var spec=metadata.GetMethodSpecification((MethodSpecificationHandle)token);if(spec.Method.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)spec.Method);if(member.Parent.Kind!=HandleKind.TypeReference)return null;
        var owner=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);string name=metadata.GetString(member.Name);
        if(metadata.GetString(owner.Namespace)!="System" || metadata.GetString(owner.Name)!="Enum" || name is not ("GetNames" or "GetValues" or "GetName" or "IsDefined" or "Parse" or "TryParse"))return null;
        var arguments=spec.DecodeSignature(signatures,caller.Generic).ToArray();
        if(arguments.Length!=1 || !arguments[0].IsEnum)throw new CompilationException("Generic Enum APIs require a closed enum type");
        var helper=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.EnumMetadata`1");
        if(helper.IsNil)throw new CompilationException("Enum metadata APIs require the collections profile");
        var requested=member.DecodeMethodSignature(signatures,new GenericContext([],arguments));var context=new GenericContext(arguments,[]);
        foreach(var method in metadata.GetTypeDefinition(helper).GetMethods()){
            var definition=metadata.GetMethodDefinition(method);if(metadata.GetString(definition.Name)!=name)continue;
            var signature=definition.DecodeSignature(signatures,context);
            if(!signature.Header.IsInstance && signature.ReturnType==requested.ReturnType && signature.ParameterTypes.SequenceEqual(requested.ParameterTypes))return Discover(method,context:context);
        }
        throw new CompilationException("Unsupported generic Enum overload: "+name);
    }
}
