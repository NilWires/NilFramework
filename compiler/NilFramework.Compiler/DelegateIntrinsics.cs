using System.Reflection.Emit;
using System.Reflection.Metadata;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    internal bool DelegateTargetCompatible(CliType callback,CliType handle,CliType receiver)
    {
        if(handle.Kind!=TypeKind.MethodHandle || !methods.TryGetValue(System.Reflection.Metadata.Ecma335.MetadataTokens.MethodDefinitionHandle(handle.Token),out var target)) return false;
        var signature=DelegateSignature(callback);
        if(target.Native || !(target.Signature.ReturnType==signature.Result || signature.Result.IsReference && target.Signature.ReturnType.IsReference && Accepts(signature.Result,target.Signature.ReturnType)) || target.Arguments.Length!=signature.Parameters.Length+(target.IsStatic ? 0 : 1)) return false;
        if(target.IsStatic ? receiver.Kind!=TypeKind.Null : !Accepts(DelegateReceiver(target),receiver))return false;
        CliType[] parameters=signature.Parameters;
        return target.Arguments.Skip(target.IsStatic ? 0 : 1).Zip(parameters,(t,p) => t==p || t.IsReference && p.IsReference && Accepts(t,p)).All(x => x);
    }
    private RuntimeIntrinsic? DelegateIntrinsic(Instruction instruction,EntityHandle handle)
    {
        if(instruction.Op!=OpCodes.Newobj && instruction.Op!=OpCodes.Call && instruction.Op!=OpCodes.Callvirt) return null;
        if(handle.Kind==HandleKind.MethodSpecification) {
            var spec=metadata.GetMethodSpecification((MethodSpecificationHandle)handle);
            if(spec.Method.Kind!=HandleKind.MemberReference) return null;
            var m=metadata.GetMemberReference((MemberReferenceHandle)spec.Method);
            if(m.Parent.Kind!=HandleKind.TypeReference) return null;
            var owner=metadata.GetTypeReference((TypeReferenceHandle)m.Parent);
            if(metadata.GetString(owner.Namespace)!="System.Threading" || metadata.GetString(owner.Name)!="Interlocked" || metadata.GetString(m.Name)!="CompareExchange") return null;
            var args=spec.DecodeSignature(signatures,null);
            if(args.Length!=1 || !args[0].IsReference) return null;
            return new("ha_ref_cas",[new(TypeKind.ByRef,Element:args[0]),args[0],args[0]],args[0],Special:"ref_cas",NullableResult:true);
        }
        CliType? type=null; string name;
        if(handle.Kind==HandleKind.MethodDefinition) {
            var method=metadata.GetMethodDefinition((MethodDefinitionHandle)handle);
            type=DefinedType(method.GetDeclaringType()); if(type.Kind!=TypeKind.Delegate) return null;
            name=metadata.GetString(method.Name);
        } else if(handle.Kind==HandleKind.MemberReference) {
            var member=metadata.GetMemberReference((MemberReferenceHandle)handle);
            if(member.Parent.Kind is HandleKind.TypeSpecification or HandleKind.TypeDefinition){
                type=ResolveOwner(member.Parent,activeMethod?.Generic??GenericContext.Empty);
                if(type.Kind!=TypeKind.Delegate)return null;
                name=metadata.GetString(member.Name);
            } else {
            if(member.Parent.Kind!=HandleKind.TypeReference) return null;
            var owner=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if(metadata.GetString(owner.Namespace)!="System") return null;
            name=metadata.GetString(member.Name);
            if(metadata.GetString(owner.Name)=="Delegate") {
                if(name is "Combine" or "Remove") return new(name=="Combine" ? "ha_delegate_combine" : "ha_delegate_remove",[CliType.Object,CliType.Object],CliType.Object,NullableResult:true);
                if(name is "op_Equality" or "op_Inequality") return new("ha_delegate_equal",[CliType.Object,CliType.Object],CliType.Boolean,Special:name=="op_Inequality" ? "invert" : "");
                return null;
            }
            if(metadata.GetString(owner.Name)=="Action") type=CliType.Action;
            else {
                // Binary profiles keep Roslyn's canonical corelib references.
                // Resolve those references to the supplied delegate definition,
                // just as generic delegates reached through TypeSpec are bound.
                if(!NilFramework.Experiments.DotNetTypeSystem.ResolverContext.IsProfileContract("System",metadata.GetString(owner.Name)))return null;
                type=ResolveOwner(member.Parent,activeMethod?.Generic??GenericContext.Empty);
                if(type.Kind!=TypeKind.Delegate)return null;
            }
            }
        } else return null;
        if(name==".ctor" && instruction.Op==OpCodes.Newobj) {
            DelegateSignature(type);
            return new("ha_delegate_new",[CliType.Object,CliType.MethodHandle],type,Constructor:true,Special:"delegate_new");
        }
        if(name=="Invoke") {
            var signature=DelegateSignature(type);
            if(handle.Kind==HandleKind.MemberReference){
                var requested=metadata.GetMemberReference((MemberReferenceHandle)handle).DecodeMethodSignature(signatures,TypeContext(type));
                if(!requested.Header.IsInstance || requested.GenericParameterCount!=0 || requested.ReturnType!=signature.Result || !requested.ParameterTypes.SequenceEqual(signature.Parameters))
                    throw new CompilationException("Invalid delegate Invoke member signature");
            }
            var args=new[]{type}.Concat(signature.Parameters).ToArray();
            if(type.GenericArguments!=null)
                return new(ManagedDelegateName(type)+"_invoke",args,signature.Result,true,Special:"callback_invoke",NullableResult:signature.Result.IsReference);
            if(!type.Definition.IsNil && signature.Parameters.All(NativeScalar) && (signature.Result==CliType.Void || NativeScalar(signature.Result)))
                return new(CallbackName(type)+"_invoke",args,signature.Result,true,Special:"callback_invoke",NullableResult:signature.Result.IsReference);
            if(signature.Result!=CliType.Void || signature.Parameters.Length>2 || signature.Parameters.Any(t=>!t.IsReference))
                return new(ManagedDelegateName(type)+"_invoke",args,signature.Result,true,Special:"callback_invoke",NullableResult:signature.Result.IsReference);
            return new("ha_delegate_invoke"+signature.Parameters.Length,args,CliType.Void,true);
        }
        return null;
    }
}
