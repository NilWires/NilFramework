using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private readonly Dictionary<CliType,MethodModel> floatingFormatters=[];
    private MethodModel FloatingFormatter(CliType type)
    {
        if(floatingFormatters.TryGetValue(type,out var known))return known;
        var helper=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.FloatingFormat");
        if(helper.IsNil)throw new CompilationException("Floating point text requires the framework formatting profile");
        string name=type==CliType.Single?"FormatSingle":"FormatDouble";
        var candidates=metadata.GetTypeDefinition(helper).GetMethods().Where(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)==name).ToArray();
        if(candidates.Length!=1)throw new CompilationException("Invalid floating point formatter contract: one exact entry is required");
        var handle=candidates[0];
        var definition=metadata.GetMethodDefinition(handle);var signature=definition.DecodeSignature(signatures,null);
        if((definition.Attributes&MethodAttributes.Static)==0 || signature.GenericParameterCount!=0 || signature.ReturnType!=CliType.String || !signature.ParameterTypes.SequenceEqual(new[]{type,CliType.String}))throw new CompilationException("Invalid floating point formatter contract");
        var method=Discover(handle);floatingFormatters.Add(type,method);return method;
    }
    private RuntimeIntrinsic FloatingString(CliType type,bool formatArgument=false)=>new(FloatingFormatter(type).Symbol,
        new[]{new CliType(TypeKind.ByRef,Element:type,ReadOnly:true)}.Concat(formatArgument?new[]{CliType.String}:[]).ToArray(),CliType.String,Receiver:true,Special:"scalar_string");
    private RuntimeIntrinsic? FloatingIntrinsic(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind==HandleKind.MethodDefinition){
            var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            if(TypeName(method.GetDeclaringType())!="NilFramework.CompilerServices.FloatingFormat")return null;
            string name=metadata.GetString(method.Name);if(name is not ("DoubleBits" or "SingleBits"))return null;
            var signature=method.DecodeSignature(signatures,null);var type=name=="DoubleBits"?CliType.Double:CliType.Single;var result=name=="DoubleBits"?CliType.UInt64:CliType.UInt32;
            if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=result || !signature.ParameterTypes.SequenceEqual(new[]{type}))throw new CompilationException("Invalid floating point bit accessor contract");
            return new("",[type],result,Special:"numeric_bitcast");
        }
        if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);
        if(member.Parent.Kind!=HandleKind.TypeReference || metadata.GetString(member.Name)!="ToString")return null;
        var owner=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);string ownerName=metadata.GetString(owner.Name);
        if(metadata.GetString(owner.Namespace)!="System" || ownerName is not ("Double" or "Single"))return null;
        var requested=member.DecodeMethodSignature(signatures,null);
        if(!requested.Header.IsInstance || requested.ReturnType!=CliType.String || requested.ParameterTypes.Length>1 || requested.ParameterTypes.Any(t=>t!=CliType.String))return null;
        return FloatingString(ownerName=="Double"?CliType.Double:CliType.Single,requested.ParameterTypes.Length==1);
    }
    private MethodModel? ResolveFloatingFormat(Instruction instruction,MethodModel caller)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);
        if(member.Parent.Kind==HandleKind.TypeReference && metadata.GetString(member.Name) is "Parse" or "TryParse"){
            var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);string name=metadata.GetString(parent.Name);
            if(metadata.GetString(parent.Namespace)=="System" && name is "Double" or "Single"){
                var requested=member.DecodeMethodSignature(signatures,null);var type=name=="Double"?CliType.Double:CliType.Single;bool attempt=metadata.GetString(member.Name)=="TryParse";
                var parameters=attempt?new[]{CliType.String,new CliType(TypeKind.ByRef,Element:type)}:new[]{CliType.String};
                if(requested.Header.IsInstance || requested.ReturnType!=(attempt?CliType.Boolean:type) || !requested.ParameterTypes.SequenceEqual(parameters))return null;
                var helper=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.FloatingFormat");
                if(helper.IsNil)throw new CompilationException("Floating point parsing requires the framework numeric profile");
                string target=(attempt?"TryParse":"Parse")+name;
                var methods=metadata.GetTypeDefinition(helper).GetMethods().Where(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)==target).ToArray();
                if(methods.Length!=1)throw new CompilationException("Invalid floating point parser contract");
                var definition=metadata.GetMethodDefinition(methods[0]);var parserSignature=definition.DecodeSignature(signatures,null);
                if(parserSignature.Header.IsInstance || parserSignature.GenericParameterCount!=0 || parserSignature.ReturnType!=requested.ReturnType || !parserSignature.ParameterTypes.SequenceEqual(parameters))throw new CompilationException("Invalid floating point parser contract");
                return Discover(methods[0]);
            }
        }
        if(member.Parent.Kind!=HandleKind.TypeSpecification || metadata.GetString(member.Name)!="FormatValue")return null;
        var owner=ResolveOwner(member.Parent,caller.Generic);
        if(owner.Definition.IsNil || TypeName(owner.Definition)!="NilFramework.CompilerServices.EnumFormatting`1" || owner.GenericArguments is not {Length:1} args || !args[0].IsFloat)return null;
        var signature=member.DecodeMethodSignature(signatures,new GenericContext(args,[]));
        if(signature.Header.IsInstance || signature.ReturnType!=CliType.String || !signature.ParameterTypes.SequenceEqual(new[]{args[0],CliType.String}))throw new CompilationException("Invalid floating point generic format contract");
        return FloatingFormatter(args[0]);
    }
}
