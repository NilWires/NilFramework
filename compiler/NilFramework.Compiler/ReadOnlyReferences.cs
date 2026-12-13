using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Emit;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool HasReadOnlyAttribute(CustomAttributeHandleCollection attributes)
    {
        foreach(var handle in attributes){var a=metadata.GetCustomAttribute(handle);
            if(a.Constructor.Kind!=HandleKind.MemberReference)continue;
            var ctor=metadata.GetMemberReference((MemberReferenceHandle)a.Constructor);
            if(ctor.Parent.Kind!=HandleKind.TypeReference)continue;
            var type=metadata.GetTypeReference((TypeReferenceHandle)ctor.Parent);
            if(metadata.GetString(type.Namespace)=="System.Runtime.CompilerServices" && metadata.GetString(type.Name) is "IsReadOnlyAttribute" or "RequiresLocationAttribute")return true;
        }return false;
    }
    private MethodSignature<CliType> ReadOnlySignature(MethodDefinition definition,MethodSignature<CliType> signature)
    {
        var args=signature.ParameterTypes.ToArray();var result=signature.ReturnType;
        foreach(var handle in definition.GetParameters()){
            var p=metadata.GetParameter(handle);if(!HasReadOnlyAttribute(p.GetCustomAttributes()))continue;
            if(p.SequenceNumber==0 && result.IsByRef)result=result with {ReadOnly=true};
            else if(p.SequenceNumber>0 && p.SequenceNumber<=args.Length && args[p.SequenceNumber-1].IsByRef)args[p.SequenceNumber-1]=args[p.SequenceNumber-1] with {ReadOnly=true};
        }
        return new(signature.Header,result,signature.RequiredParameterCount,signature.GenericParameterCount,args.ToImmutableArray());
    }
    private bool ReadOnlyReceiver(MethodDefinition definition)=>metadata.GetString(definition.Name)!=".ctor" &&
        (HasReadOnlyAttribute(definition.GetCustomAttributes()) || HasReadOnlyAttribute(metadata.GetTypeDefinition(definition.GetDeclaringType()).GetCustomAttributes()));
    internal bool ReadOnlyArrayAddress(MethodModel method,Instruction instruction)=>method.Instructions.Any(i=>i.Next==instruction.Offset && i.Op==OpCodes.Readonly);
    private void ValidateReadOnlyPrefix(MethodModel method,Instruction prefix)
    {
        var next=method.Instructions.FirstOrDefault(i=>i.Offset==prefix.Next);
        if(next==null || next.Op!=OpCodes.Ldelema)throw new CompilationException("readonly prefix must immediately precede ldelema");
        if(method.Instructions.Any(i=>i.BranchTargets.Contains(next.Offset)) || method.Regions.Any(r=>r.TryOffset==next.Offset || r.TryOffset+r.TryLength==next.Offset || r.HandlerOffset==next.Offset || r.HandlerOffset+r.HandlerLength==next.Offset || r.Kind==ExceptionRegionKind.Filter && r.FilterOffset==next.Offset))
            throw new CompilationException("Control flow or exception boundary cannot split readonly prefix and ldelema");
    }
    internal bool ReadOnlyField(MethodModel method,FieldModel field)=>(metadata.GetFieldDefinition(field.Handle).Attributes & System.Reflection.FieldAttributes.InitOnly)!=0 &&
        (!method.IsConstructor || metadata.GetMethodDefinition(method.Handle).GetDeclaringType()!=field.Owner.Handle);
    internal bool ReadOnlyStaticField(MethodModel method,Instruction instruction)
    {
        var field=StaticField(instruction);var definition=metadata.GetFieldDefinition(field.Layout.Fields[field.Index-4].Handle);
        return (definition.Attributes & System.Reflection.FieldAttributes.InitOnly)!=0 &&
            (metadata.GetString(metadata.GetMethodDefinition(method.Handle).Name)!=".cctor" || metadata.GetMethodDefinition(method.Handle).GetDeclaringType()!=field.Layout.Type.Definition);
    }
}
