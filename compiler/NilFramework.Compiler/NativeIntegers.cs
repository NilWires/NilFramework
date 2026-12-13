using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    internal (CliType Type,string Value)? NativeIntegerConstant(Instruction instruction)
    {
        if(instruction.Op==OpCodes.Sizeof){
            var type=TokenType(instruction);
            if(!type.IsInteger && !type.IsFloat)throw new CompilationException("Bounded sizeof supports scalar unmanaged types only; managed references and struct layout require an explicit interop contract");
            int size=type.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean?1:type.Kind is TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Char?2:type.Bits/8;
            return(CliType.Int32,size.ToString());
        }
        if(instruction.Op!=OpCodes.Ldsfld)return null;
        var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);if(member.Parent.Kind!=HandleKind.TypeReference || metadata.GetString(member.Name)!="Zero")return null;
        var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if(metadata.GetString(parent.Namespace)!="System" || metadata.GetString(parent.Name) is not ("IntPtr" or "UIntPtr"))return null;
        var typeOfField=signatures.GetTypeFromReference(metadata,(TypeReferenceHandle)member.Parent,(byte)SignatureTypeKind.ValueType);
        if(member.DecodeFieldSignature(signatures,null)!=typeOfField)throw new CompilationException("Invalid native integer zero contract");
        return(typeOfField,"0");
    }
    private RuntimeIntrinsic? NativeIntegerIntrinsic(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);if(member.Parent.Kind!=HandleKind.TypeReference)return null;
        var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        string typeName=metadata.GetString(parent.Name),name=metadata.GetString(member.Name);
        if(metadata.GetString(parent.Namespace)!="System" || typeName is not ("IntPtr" or "UIntPtr"))return null;
        var own=CliType.Native(pointerBits,typeName=="UIntPtr");
        var signature=member.DecodeMethodSignature(signatures,null);var parameters=signature.ParameterTypes.ToArray();
        bool instance=signature.Header.IsInstance;
        var args=instance?new[]{new CliType(TypeKind.ByRef,Element:own,ReadOnly:name!=".ctor")}.Concat(parameters).ToArray():parameters;
        if(signature.GenericParameterCount!=0)throw new CompilationException("Invalid native integer member contract");
        if(!instance && parameters.Length==0 && name is "get_Size" or "get_MaxValue" or "get_MinValue"){
            var result=name=="get_Size"?CliType.Int32:own;if(signature.ReturnType!=result)throw new CompilationException("Invalid native integer constant contract");
            string value=name=="get_Size"?(pointerBits/8).ToString(System.Globalization.CultureInfo.InvariantCulture):name=="get_MinValue"?(own.Kind==TypeKind.NativeUInt?"0":pointerBits==64?long.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture):int.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture)):own.Kind==TypeKind.NativeUInt?(pointerBits==64?ulong.MaxValue.ToString():uint.MaxValue.ToString()):pointerBits==64?long.MaxValue.ToString():int.MaxValue.ToString();
            return new(value,[],result,Special:"native_constant");
        }
        if(instance && name==".ctor" && parameters.Length==1 && !parameters[0].IsNativeInteger && parameters[0].IsInteger && parameters[0].Bits>=32 && signature.ReturnType==CliType.Void){
            bool create=instruction.Op==OpCodes.Newobj;
            return new("",create?parameters:args,create?own:CliType.Void,Receiver:!create,Constructor:create,Special:create?"native_construct":"native_store");
        }
        if(instance && parameters.Length==0 && name is "ToInt32" or "ToInt64" or "ToUInt32" or "ToUInt64"){
            var result=name=="ToInt32"?CliType.Int32:name=="ToInt64"?CliType.Int64:name=="ToUInt32"?CliType.UInt32:CliType.UInt64;
            if(signature.ReturnType!=result)throw new CompilationException("Invalid native integer conversion contract");
            return new("",args,result,Receiver:true,Special:"native_convert");
        }
        if(instance && parameters.Length==0 && name=="ToString" && signature.ReturnType==CliType.String)return new("",args,CliType.String,Receiver:true,Special:"native_string");
        if(instance && parameters.Length==0 && name=="GetHashCode" && signature.ReturnType==CliType.Int32)return new("",args,CliType.Int32,Receiver:true,Special:"native_hash");
        if(instance && parameters.SequenceEqual(new[]{own}) && name=="Equals" && signature.ReturnType==CliType.Boolean)return new("",args,CliType.Boolean,Receiver:true,Special:"native_equals");
        return null;
    }
    private string? EmitNativeIntegerIntrinsic(RuntimeIntrinsic intrinsic,string[] values,Action<string> line,Func<string> fresh,Func<string,string> addressOf,Action<string> label,Func<int,string> failure)
    {
        if(!intrinsic.Special.StartsWith("native_"))return null;
        if(intrinsic.Special=="native_constant")return intrinsic.Runtime;
        var source=intrinsic.Arguments[0];string value=values[0];
        if(source.IsByRef){string address=addressOf(value),bad=fresh(),next="native_receiver"+fresh()[1..];line($"{bad} = icmp eq ptr {address},null");line($"br i1 {bad},label %{failure(3)},label %{next}");label(next);source=source.Element!;value=fresh();line($"{value} = load {source.Llvm},ptr {address},align 4");}
        if(intrinsic.Special=="native_equals"){string comparison=fresh(),result=fresh();line($"{comparison} = icmp eq {source.Llvm} {value},{values[1]}");line($"{result} = zext i1 {comparison} to i32");return result;}
        if(intrinsic.Special=="native_hash"){
            if(source.Bits==32)return value;
            string high=fresh(),low=fresh(),upper=fresh(),result=fresh();line($"{high} = lshr i64 {value},32");line($"{low} = trunc i64 {value} to i32");line($"{upper} = trunc i64 {high} to i32");line($"{result} = xor i32 {low},{upper}");return result;
        }
        if(intrinsic.Special=="native_string"){
            bool unsigned=source.Kind==TypeKind.NativeUInt;
            if(unsigned && source.Bits==32){string wide=fresh();line($"{wide} = zext i32 {value} to i64");value=wide;}
            string result=fresh();line($"{result} = call ptr @{(unsigned?"ha_uint64_string":source.Bits==64?"ha_int64_string":"ha_int32_string")}(ptr %ctx,{(unsigned?"i64":source.Llvm)} {value})");return result;
        }
        var target=intrinsic.Special=="native_store"?intrinsic.Arguments[0].Element!:intrinsic.Result;
        if(intrinsic.Special=="native_store"){source=intrinsic.Arguments[1];value=values[1];}
        bool unsignedSource=source.Kind is TypeKind.UInt32 or TypeKind.UInt64 or TypeKind.NativeUInt;
        if(source.Bits>target.Bits){
            string tooHigh=fresh(),bad=tooHigh;
            line($"{tooHigh} = icmp {(unsignedSource?"ugt":"sgt")} i64 {value},{(unsignedSource?uint.MaxValue.ToString():int.MaxValue.ToString())}");
            if(!unsignedSource){string tooLow=fresh();bad=fresh();line($"{tooLow} = icmp slt i64 {value},-2147483648");line($"{bad} = or i1 {tooHigh},{tooLow}");}
            string next="native_convert"+fresh()[1..];line($"br i1 {bad},label %{failure(9)},label %{next}");label(next);
        }
        if(source.Bits!=target.Bits){string converted=fresh();line($"{converted} = {(source.Bits>target.Bits?"trunc":unsignedSource?"zext":"sext")} {source.Llvm} {value} to {target.Llvm}");value=converted;}
        if(intrinsic.Special=="native_store")line($"store {target.Llvm} {value},ptr {addressOf(values[0])},align 4");
        return value;
    }
}
