using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.Emit;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private RuntimeIntrinsic? ConstrainedObjectIntrinsic(Instruction instruction)
    {
        if(activeMethod==null || instruction.Op!=OpCodes.Callvirt)return null;
        var previous=activeMethod.Instructions.LastOrDefault(i=>i.Next==instruction.Offset);
        if(previous?.Op!=OpCodes.Constrained)return null;
        var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);
        if(member.Parent.Kind!=HandleKind.TypeReference)return null;
        var owner=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if(metadata.GetString(owner.Namespace)!="System" || metadata.GetString(owner.Name) is not ("Object" or "ValueType"))return null;
        string name=metadata.GetString(member.Name);if(name is not ("Equals" or "GetHashCode" or "ToString"))return null;
        var signature=member.DecodeMethodSignature(signatures,null);
        if(!signature.Header.IsInstance || (name=="Equals"?!signature.ParameterTypes.SequenceEqual(new[]{CliType.Object}) || signature.ReturnType!=CliType.Boolean:signature.ParameterTypes.Length!=0 || signature.ReturnType!=(name=="ToString"?CliType.String:CliType.Int32)))return null;
        var type=TokenType(previous);if(type.IsEnum && name=="ToString")return null;
        ValidateConstrainedIntrinsic(instruction);
        if(type==CliType.Boolean && name=="ToString")return BooleanString();
        if(type.IsFloat && name=="ToString")return FloatingString(type);
        if(type.Kind==TypeKind.ValueType && !type.Definition.IsNil){
            var request=new DispatchBindingRequest(ExportBindingType(type),null,"System.Object."+name);
            var binding=bindingResolver==null?null:ResolverCall("constrained "+name,()=>bindingResolver.ResolveDispatch(request));
            var implementation=binding==null?(bindingResolver==null?(name=="ToString"?LegacyStringOverride(type):LegacyEqualityOverride(type,name=="GetHashCode")):null):DiscoverBinding(NormalizeBinding(binding));
            if(implementation!=null)return new(implementation.Symbol,implementation.Arguments,implementation.Signature.ReturnType,Receiver:true,Special:"constrained_local",NullableResult:name=="ToString");
        }
        if(!type.IsReference)RememberBox(type);
        string runtime;
        if(name=="ToString"){enumObjectString=true;runtime="ha_enum_object_string";}
        else {needsObjectEquality=true;runtime=name=="Equals"?"ha_object_equals_instance":"ha_object_hash";}
        return new(runtime,new[]{new CliType(TypeKind.ByRef,Element:type,ReadOnly:true)}.Concat(signature.ParameterTypes).ToArray(),signature.ReturnType,Receiver:true,Special:type.IsReference?"constrained_reference":"constrained_box",NullableResult:name=="ToString");
    }
}
