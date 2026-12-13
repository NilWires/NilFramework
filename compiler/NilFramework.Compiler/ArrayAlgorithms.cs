using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private MethodModel? ResolveArrayAlgorithm(Instruction instruction,MethodModel caller)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind!=HandleKind.MethodSpecification)return null;
        var spec=metadata.GetMethodSpecification((MethodSpecificationHandle)token);
        if(spec.Method.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)spec.Method);
        if(member.Parent.Kind!=HandleKind.TypeReference)return null;
        var owner=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        string name=metadata.GetString(member.Name);
        if(metadata.GetString(owner.Namespace)!="System" || metadata.GetString(owner.Name)!="Array" || name is not ("Empty" or "Sort" or "BinarySearch" or "Find" or "FindLast" or "FindAll" or "FindIndex" or "FindLastIndex" or "Exists" or "TrueForAll" or "ForEach" or "ConvertAll"))return null;
        var arguments=spec.DecodeSignature(signatures,caller.Generic).ToArray();
        string helperName=name=="Empty"&&arguments.Length==1?"ArrayEmpty`1":arguments.Length==1?"ArrayAlgorithms`1":arguments.Length==2 && name=="Sort"?"ArrayPairAlgorithms`2":arguments.Length==2 && name=="ConvertAll"?"ArrayMapping`2":throw new CompilationException("Unsupported Array generic arity");
        var requested=member.DecodeMethodSignature(signatures,new GenericContext([],arguments));
        var helper=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices."+helperName);
        if(helper.IsNil)throw new CompilationException("Array algorithms require the collections profile");
        var context=new GenericContext(arguments,[]);
        foreach(var method in metadata.GetTypeDefinition(helper).GetMethods()){
            var definition=metadata.GetMethodDefinition(method);if(metadata.GetString(definition.Name)!=name)continue;
            var signature=definition.DecodeSignature(signatures,context);
            if(!signature.Header.IsInstance && signature.ReturnType==requested.ReturnType && signature.ParameterTypes.SequenceEqual(requested.ParameterTypes))return Discover(method,context:context);
        }
        throw new CompilationException("Unsupported Array algorithm overload: "+name);
    }
}
