using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool enumHasFlag;
    private readonly HashSet<CliType> constrainedEnumHasFlags=[];
    private RuntimeIntrinsic? EnumHasFlagIntrinsic(Instruction instruction)
    {
        if(instruction.Op!=System.Reflection.Emit.OpCodes.Call && instruction.Op!=System.Reflection.Emit.OpCodes.Callvirt)return null;
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);
        if(member.Parent.Kind!=HandleKind.TypeReference || metadata.GetString(member.Name)!="HasFlag")return null;
        var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if(metadata.GetString(parent.Namespace)!="System" || metadata.GetString(parent.Name)!="Enum")return null;
        var signature=member.DecodeMethodSignature(signatures,null);
        if(!signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=CliType.Boolean || !signature.ParameterTypes.SequenceEqual(new[]{CliType.EnumBase}))throw new CompilationException("Invalid Enum.HasFlag contract");
        var preceding=activeMethod?.Instructions.LastOrDefault(i=>i.Next==instruction.Offset);
        if(preceding?.Op==System.Reflection.Emit.OpCodes.Constrained && TokenType(preceding) is {IsEnum:true} type){
            ValidateConstrainedIntrinsic(instruction);RememberBox(type);constrainedEnumHasFlags.Add(type);
            return new("ha_enum_hasflag_"+ValueSymbol(type),[new CliType(TypeKind.ByRef,Element:type,ReadOnly:true),CliType.EnumBase],CliType.Boolean,Receiver:true,Special:"constrained_enum_hasflag");
        }
        enumHasFlag=true;
        return new("ha_enum_hasflag",[CliType.EnumBase,CliType.EnumBase],CliType.Boolean,Receiver:true,Special:"enum_hasflag");
    }
    private void EmitEnumHasFlag(StringBuilder output)
    {
        foreach(var type in constrainedEnumHasFlags){
            string box=BoxSymbol(type),pair=new CliType(TypeKind.ByRef,Element:type).Llvm;
            int width=type.Kind is TypeKind.SByte or TypeKind.Byte?8:type.Kind is TypeKind.Int16 or TypeKind.UInt16?16:0;
            string load=width==0?$"  %left = load {type.Llvm},ptr %address,align 4":$"  %small = load i{width},ptr %address,align 1\n  %left = {(type.Kind is TypeKind.SByte or TypeKind.Int16?"sext":"zext")} i{width} %small to i32";
            output.AppendLine($"define private i32 @ha_enum_hasflag_{ValueSymbol(type)}(ptr %ctx,{pair} %receiver,ptr %flag) {{\nentry:\n  %address = extractvalue {pair} %receiver,0\n  %badreceiver = icmp eq ptr %address,null\n  br i1 %badreceiver,label %receiver_null,label %checkflag\nreceiver_null:\n  call void @ha_exception_raise(ptr %ctx,i32 3)\n  ret i32 0\ncheckflag:\n  %nil = icmp eq ptr %flag,null\n  br i1 %nil,label %null,label %check\nnull:\n  call void @ha_exception_raise(ptr %ctx,i32 7)\n  ret i32 0\ncheck:\n  %same = call i32 @ha_object_type_equals(ptr %flag,ptr @{box}_info)\n  %valid = icmp ne i32 %same,0\n  br i1 %valid,label %bits,label %invalid\nbits:\n  %flagptr = getelementptr %{box},ptr %flag,i32 0,i32 1\n{load}\n  %right = load {type.Llvm},ptr %flagptr,align 4\n  %masked = and {type.Llvm} %left,%right\n  %contains = icmp eq {type.Llvm} %masked,%right\n  %result = zext i1 %contains to i32\n  ret i32 %result\ninvalid:\n  call void @ha_exception_raise(ptr %ctx,i32 6)\n  ret i32 0\n}}");
        }
        if(!enumHasFlag)return;
        output.AppendLine("define private i32 @ha_enum_hasflag(ptr %ctx,ptr %value,ptr %flag) {\nentry:\n  %nil = icmp eq ptr %flag,null\n  br i1 %nil,label %null,label %check\nnull:\n  call void @ha_exception_raise(ptr %ctx,i32 7)\n  ret i32 0\ncheck:");
        int index=0;
        foreach(var type in boxedValues.Where(t=>t.IsEnum)){
            string box=BoxSymbol(type);
            output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %value,ptr @{box}_info)\n  %hit{index} = icmp ne i32 %match{index},0\n  br i1 %hit{index},label %flag{index},label %next{index}\nflag{index}:\n  %same{index} = call i32 @ha_object_type_equals(ptr %flag,ptr @{box}_info)\n  %valid{index} = icmp ne i32 %same{index},0\n  br i1 %valid{index},label %bits{index},label %invalid\nbits{index}:\n  %leftptr{index} = getelementptr %{box},ptr %value,i32 0,i32 1\n  %rightptr{index} = getelementptr %{box},ptr %flag,i32 0,i32 1\n  %left{index} = load {type.Llvm},ptr %leftptr{index},align 4\n  %right{index} = load {type.Llvm},ptr %rightptr{index},align 4\n  %masked{index} = and {type.Llvm} %left{index},%right{index}\n  %contains{index} = icmp eq {type.Llvm} %masked{index},%right{index}\n  %result{index} = zext i1 %contains{index} to i32\n  ret i32 %result{index}\nnext{index}:");index++;
        }
        output.AppendLine("  br label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx,i32 6)\n  ret i32 0\n}");
    }
}
