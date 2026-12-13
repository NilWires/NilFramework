using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool objectTypes;
    private readonly Dictionary<CliType,int> objectTypeIds=[];
    private RuntimeIntrinsic? ObjectTypeIntrinsic(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind==HandleKind.MethodDefinition){
            var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            if(TypeName(method.GetDeclaringType())!="NilFramework.CompilerServices.TypeMetadata" || metadata.GetString(method.Name)!="ObjectId")return null;
            var signature=method.DecodeSignature(signatures,null);
            if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=CliType.Int32 || !signature.ParameterTypes.SequenceEqual(new[]{CliType.Object}))throw new CompilationException("Invalid Object.GetType descriptor contract");
            objectTypes=true;return new("ha_object_type_id",[CliType.Object],CliType.Int32,Special:"type_metadata_object_id");
        }
        if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);if(member.Parent.Kind!=HandleKind.TypeReference || metadata.GetString(member.Name)!="GetType")return null;
        var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);string parentName=metadata.GetString(parent.Name);
        if(metadata.GetString(parent.Namespace)!="System" || parentName is not ("Object" or "ValueType" or "Enum" or "Array" or "String" or "Delegate" or "Type") && ExceptionTypes.Resolve(parentName)==null)return null;
        var requested=member.DecodeMethodSignature(signatures,null);
        if(parentName=="Type" && (!requested.Header.IsInstance || requested.ParameterTypes.Length!=0))return null;
        if(!requested.Header.IsInstance || requested.GenericParameterCount!=0 || requested.ParameterTypes.Length!=0 || requested.ReturnType.Definition.IsNil || ProfileTypeName(requested.ReturnType.Definition)!="System.Type")throw new CompilationException("Invalid Object.GetType call contract");
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.TypeMetadata");if(owner.IsNil)throw new CompilationException("Object.GetType requires the bounded type profile");
        var previous=activeMethod?.Instructions.LastOrDefault(i=>i.Next==instruction.Offset);
        CliType? constrained=previous?.Op==System.Reflection.Emit.OpCodes.Constrained?TokenType(previous):null;
        if(constrained!=null)ValidateConstrainedIntrinsic(instruction);
        if(constrained is {IsReference:false}){
            int id=RememberRuntimeType(NullableElement(constrained)??constrained);
            var getters=metadata.GetTypeDefinition(owner).GetMethods().Where(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="Get").ToArray();
            if(getters.Length!=1)throw new CompilationException("Invalid known value GetType helper contract");
            var get=getters[0];
            var getSignature=metadata.GetMethodDefinition(get).DecodeSignature(signatures,null);
            if(getSignature.Header.IsInstance || getSignature.GenericParameterCount!=0 || getSignature.ReturnType!=requested.ReturnType || !getSignature.ParameterTypes.SequenceEqual(new[]{CliType.Int32}))throw new CompilationException("Invalid known value GetType helper contract");
            var getter=Discover(get);return new(getter.Symbol,[new CliType(TypeKind.ByRef,Element:constrained,ReadOnly:true)],requested.ReturnType,Receiver:true,Special:"type_metadata_known",ExceptionKind:id);
        }
        var handles=metadata.GetTypeDefinition(owner).GetMethods().Where(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="OfObject").ToArray();
        if(handles.Length!=1)throw new CompilationException("Invalid Object.GetType helper contract");
        var definition=metadata.GetMethodDefinition(handles[0]);var signatureOfObject=definition.DecodeSignature(signatures,null);
        if(signatureOfObject.Header.IsInstance || signatureOfObject.GenericParameterCount!=0 || signatureOfObject.ReturnType!=requested.ReturnType || !signatureOfObject.ParameterTypes.SequenceEqual(new[]{CliType.Object}))throw new CompilationException("Invalid Object.GetType helper contract");
        objectTypes=true;var target=Discover(handles[0]);return new(target.Symbol,constrained==null?[CliType.Object]:[new CliType(TypeKind.ByRef,Element:constrained,ReadOnly:true)],target.Signature.ReturnType,Receiver:true,Special:constrained==null?"type_metadata_object_get":"constrained_reference");
    }
    private void DiscoverObjectTypes()
    {
        if(!objectTypes)return;
        var candidates=ReferenceCandidates().Append(CliType.Object).Append(CliType.String)
            .Concat(Enumerable.Range(1,19).Select(i=>new CliType(TypeKind.Exception,Token:i)))
            .Concat(signatures.DelegateInstances).Append(CliType.Action).Append(CliType.PinCallback).Distinct().ToArray();
        foreach(var actual in candidates){
            if(objectTypeIds.ContainsKey(actual))continue;
            var type=actual.Kind==TypeKind.Boxed?actual.Element!:actual;
            objectTypeIds.Add(actual,RememberRuntimeType(type));
        }
    }
    private void EmitObjectTypes(StringBuilder output)
    {
        if(!objectTypes)return;
        output.AppendLine("define private i32 @ha_object_type_id(ptr %ctx,ptr %object) {\nentry:");int index=0;
        foreach(var pair in objectTypeIds){
            output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %object,ptr {TypeInfo(pair.Key)})\n  %ok{index} = icmp ne i32 %match{index},0\n  br i1 %ok{index},label %hit{index},label %next{index}\nhit{index}:\n  ret i32 {pair.Value}\nnext{index}:");index++;
        }
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx,i32 13)\n  ret i32 -1\n}");
    }
}
