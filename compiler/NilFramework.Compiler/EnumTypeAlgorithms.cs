using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private readonly HashSet<string> runtimeEnumOperations=[];
    private readonly Dictionary<(CliType Type,string Operation),MethodModel> runtimeEnumTargets=[];
    private bool enumIntegralBits;
    private MethodModel? ResolveTypeEnumAlgorithm(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);if(member.Parent.Kind!=HandleKind.TypeReference)return null;
        var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);string name=metadata.GetString(member.Name);
        if(metadata.GetString(parent.Namespace)!="System" || metadata.GetString(parent.Name)!="Enum" || name is not ("GetNames" or "GetValues" or "GetUnderlyingType" or "GetName" or "IsDefined" or "Parse" or "TryParse"))return null;
        var requested=member.DecodeMethodSignature(signatures,null);
        if(requested.Header.IsInstance || requested.GenericParameterCount!=0 || requested.ParameterTypes.Length<1 || requested.ParameterTypes[0].Definition.IsNil || ProfileTypeName(requested.ParameterTypes[0].Definition)!="System.Type")throw new CompilationException("Invalid type-based Enum contract");
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.EnumTypeAlgorithms");if(owner.IsNil)throw new CompilationException("Type-based enum APIs require the bounded framework type profile");
        foreach(var handle in metadata.GetTypeDefinition(owner).GetMethods()){
            var method=metadata.GetMethodDefinition(handle);if(metadata.GetString(method.Name)!=name)continue;
            var signature=method.DecodeSignature(signatures,null);
            if(!signature.Header.IsInstance && signature.GenericParameterCount==0 && signature.ReturnType==requested.ReturnType && signature.ParameterTypes.SequenceEqual(requested.ParameterTypes))return Discover(handle);
        }
        throw new CompilationException("Invalid type-based Enum helper contract");
    }
    private RuntimeIntrinsic? RuntimeEnumMetadataIntrinsic(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MethodDefinition)return null;
        var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);if(TypeName(method.GetDeclaringType())!="NilFramework.CompilerServices.TypeMetadata")return null;
        string name=metadata.GetString(method.Name);
        if(name=="IntegralBits"){
            var bitsSignature=method.DecodeSignature(signatures,null);
            if(bitsSignature.Header.IsInstance || bitsSignature.GenericParameterCount!=0 || bitsSignature.ReturnType!=CliType.UInt64 || !bitsSignature.ParameterTypes.SequenceEqual(new[]{CliType.Object}))throw new CompilationException("Invalid enum integral object contract");
            enumIntegralBits=true;return new("ha_enum_integral_bits",[CliType.Object],CliType.UInt64,Special:"type_metadata_integral_bits");
        }
        if(name is not ("EnumNames" or "EnumValues" or "EnumName" or "EnumParse" or "EnumTryParse"))return null;
        var result=name=="EnumNames"?new CliType(TypeKind.Array,Element:CliType.String):name=="EnumValues"?CliType.ArrayBase:name=="EnumName"?CliType.String:CliType.Object;
        var parameters=name=="EnumName"?new[]{CliType.Int32,CliType.UInt64}:name is "EnumParse" or "EnumTryParse"?new[]{CliType.Int32,CliType.String,CliType.Boolean}:new[]{CliType.Int32};
        var signature=method.DecodeSignature(signatures,null);
        if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=result || !signature.ParameterTypes.SequenceEqual(parameters))throw new CompilationException("Invalid bounded enum table contract");
        runtimeEnumOperations.Add(name);return new("ha_type_metadata_"+name,parameters,result,Special:"type_metadata_"+name,NullableResult:name is "EnumName" or "EnumTryParse");
    }
    private void DiscoverRuntimeEnumMetadata()
    {
        if(runtimeEnumOperations.Count==0)return;
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.EnumMetadata`1");if(owner.IsNil)throw new CompilationException("Enum metadata helpers are missing");
        foreach(var type in runtimeTypeIds.Keys.Where(t=>t.IsEnum).ToArray())foreach(string operation in runtimeEnumOperations.ToArray()){
            if(runtimeEnumTargets.ContainsKey((type,operation)))continue;
            string name=operation=="EnumNames"?"GetNames":operation=="EnumValues"?"GetValues":operation=="EnumName"?"GetNameBits":operation=="EnumParse"?"ParseBoxed":"TryParseBoxed";
            var handles=metadata.GetTypeDefinition(owner).GetMethods().Where(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)==name).ToArray();
            if(handles.Length!=1)throw new CompilationException("Invalid generic enum table helper contract");
            var context=new GenericContext([type],[]);var signature=metadata.GetMethodDefinition(handles[0]).DecodeSignature(signatures,context);
            var result=operation=="EnumName"?CliType.String:operation is "EnumParse" or "EnumTryParse"?CliType.Object:new CliType(TypeKind.Array,Element:operation=="EnumNames"?CliType.String:type);
            var parameters=operation=="EnumName"?new[]{CliType.UInt64}:operation is "EnumParse" or "EnumTryParse"?new[]{CliType.String,CliType.Boolean}:Array.Empty<CliType>();
            if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || !signature.ParameterTypes.SequenceEqual(parameters) || signature.ReturnType!=result)throw new CompilationException("Invalid generic enum table helper contract");
            runtimeEnumTargets.Add((type,operation),Discover(handles[0],context:context));
        }
    }
    private void EmitRuntimeEnumMetadata(StringBuilder output)
    {
        if(enumIntegralBits){
            output.AppendLine("define private i64 @ha_enum_integral_bits(ptr %ctx,ptr %object) {\nentry:");int index=0;
            foreach(var type in boxedValues.Where(t=>t.IsInteger && !t.IsNativeInteger && t.Kind!=TypeKind.Boolean)){
                int width=type.Kind is TypeKind.Byte or TypeKind.SByte?8:type.Kind is TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Char?16:type.Bits;
                bool signed=type.Kind is TypeKind.SByte or TypeKind.Int16 or TypeKind.Int32 or TypeKind.Int64;
                output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %object,ptr @{BoxSymbol(type)}_info)\n  %ok{index} = icmp ne i32 %match{index},0\n  br i1 %ok{index},label %hit{index},label %next{index}\nhit{index}:\n  %address{index} = getelementptr %{BoxSymbol(type)},ptr %object,i32 0,i32 1\n  %value{index} = load {type.Llvm},ptr %address{index},align 4");
                if(width==64)output.AppendLine($"  ret i64 %value{index}");
                else{
                    string value=$"%value{index}";if(width<32){output.AppendLine($"  %small{index} = trunc i32 {value} to i{width}");value=$"%small{index}";}
                    output.AppendLine($"  %bits{index} = {(signed?"sext":"zext")} i{width} {value} to i64\n  ret i64 %bits{index}");
                }
                output.AppendLine($"next{index}:");index++;
            }
            output.AppendLine("  call void @ha_exception_raise(ptr %ctx,i32 6)\n  ret i64 0\n}");
        }
        foreach(string operation in runtimeEnumOperations){
            string extra=operation=="EnumName"?",i64 %bits":operation is "EnumParse" or "EnumTryParse"?",ptr %value,i32 %ignoreCase":"";
            output.AppendLine($"define private ptr @ha_type_metadata_{operation}(ptr %ctx,i32 %id{extra}) {{\nentry:\n  switch i32 %id,label %invalid [");
            foreach(var item in runtimeEnumTargets.Where(p=>p.Key.Operation==operation))output.AppendLine($"    i32 {runtimeTypeIds[item.Key.Type]},label %item{runtimeTypeIds[item.Key.Type]}");
            output.AppendLine("  ]");
            foreach(var item in runtimeEnumTargets.Where(p=>p.Key.Operation==operation)){
                int id=runtimeTypeIds[item.Key.Type];output.AppendLine($"item{id}:\n  %result{id} = call ptr @{item.Value.Symbol}(ptr %ctx{extra})\n  ret ptr %result{id}");
            }
            output.AppendLine("invalid:\n  call void @ha_exception_raise(ptr %ctx,i32 8)\n  ret ptr null\n}");
        }
    }
}
