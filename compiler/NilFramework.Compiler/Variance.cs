using System.Reflection.Metadata;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private MethodModel LegacyDispatchTarget(CliType receiver,MethodModel target)
    {
        var requested=target.Arguments[0];
        if(requested.Definition.IsNil || !IsInterface(requested.Definition) || requested.GenericArguments==null)return target;
        var interfaces=new List<CliType>();
        CliType Decode(EntityHandle handle,CliType owner)=>handle.Kind==HandleKind.TypeReference?signatures.GetTypeFromReference(metadata,(TypeReferenceHandle)handle,(byte)SignatureTypeKind.Class):ResolveOwner(handle,TypeContext(owner));
        void Interface(CliType type){
            if(type.Definition.IsNil || interfaces.Contains(type))return;
            foreach(var h in metadata.GetTypeDefinition(type.Definition).GetInterfaceImplementations()) {
                var handle=metadata.GetInterfaceImplementation(h).Interface;
                Interface(Decode(handle,type));
            }
            interfaces.Add(type);
        }
        CliType? variant=null;
        for(var current=receiver;current!=null && !current.Definition.IsNil;current=Parent(current)){
            interfaces.Clear();
            foreach(var h in metadata.GetTypeDefinition(current.Definition).GetInterfaceImplementations())Interface(Decode(metadata.GetInterfaceImplementation(h).Interface,current));
            if(interfaces.Contains(requested))return target;
            variant=interfaces.FirstOrDefault(i=>i.Definition==requested.Definition && Accepts(requested,i));
            if(variant!=null)break;
        }
        if(variant==null)return target;
        var context=new GenericContext(variant.GenericArguments??[],target.Generic.Methods);
        var signature=metadata.GetMethodDefinition(target.Handle).DecodeSignature(signatures,context);
        return target with {Signature=signature,Arguments=new[]{variant}.Concat(signature.ParameterTypes).ToArray(),Generic=context};
    }
}
