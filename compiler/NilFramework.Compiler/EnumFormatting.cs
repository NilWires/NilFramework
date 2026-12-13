using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.Emit;
using System.Text;
namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private sealed record EnumText(CliType Type, MethodModel? Formatter, (ulong Value,string Name)[] Names, int Width, bool Signed, bool Flags);
    private readonly Dictionary<CliType,EnumText> enumText=[];
    private bool enumObjectString;
    private bool compositeObjectFormats;
    private readonly Dictionary<CliType,MethodModel> objectIntegerFormatters=[];
    private readonly Dictionary<CliType,MethodModel?> stringOverrides=[];
    private readonly Dictionary<CliType,string> defaultTypeNames=[];
    private string DisplayTypeName(CliType type)
    {
        if(type.Kind==TypeKind.Boxed)return DisplayTypeName(type.Element!);
        if(type.Kind==TypeKind.Array)return DisplayTypeName(type.Element!)+"[]";
        if(type.IsEnum)return DisplayTypeName(DefinedType(type.EnumDefinition) with {Definition=type.EnumDefinition,Token=0,Kind=TypeKind.Reference});
        if(!type.Definition.IsNil){
            string Name(TypeDefinitionHandle handle){var d=metadata.GetTypeDefinition(handle);var parent=d.GetDeclaringType();return parent.IsNil?(metadata.GetString(d.Namespace) is {Length:>0} ns?ns+".":"")+metadata.GetString(d.Name):Name(parent)+"+"+metadata.GetString(d.Name);}
            return Name(type.Definition)+(type.GenericArguments is {Length:>0} args?"["+string.Join(",",args.Select(DisplayTypeName))+"]":"");
        }
        if(type==CliType.ValueTypeBase)return "System.ValueType";
        if(type.IsNativeInteger)return type.Kind==TypeKind.NativeInt?"System.IntPtr":"System.UIntPtr";
        return "System."+(type==CliType.Object?"Object":type.Kind.ToString());
    }
    private EnumText RememberEnumText(CliType type,bool formatting=true)
    {
        if(enumText.TryGetValue(type,out var known)) return formatting && known.Formatter==null?DiscoverEnumFormatter(known):known;
        int width=type.Kind is TypeKind.Byte or TypeKind.SByte ? 8 : type.Kind is TypeKind.Int16 or TypeKind.UInt16 ? 16 : type.Bits;
        bool signed=type.Kind is TypeKind.SByte or TypeKind.Int16 or TypeKind.Int32 or TypeKind.Int64;
        var definition=metadata.GetTypeDefinition(type.EnumDefinition);
        var names=new List<(ulong Value,string Name)>();
        foreach(var h in definition.GetFields()) {
            var field=metadata.GetFieldDefinition(h); var constant=field.GetDefaultValue(); if(constant.IsNil) continue;
            var c=metadata.GetConstant(constant); var bytes=metadata.GetBlobBytes(c.Value);
            ulong bits=0; for(int i=0;i<bytes.Length;i++) bits|=(ulong)bytes[i]<<(i*8);
            string name=metadata.GetString(field.Name); RememberLiteral(name); names.Add((bits,name));
        }
        bool flags=definition.GetCustomAttributes().Select(metadata.GetCustomAttribute).Any(a=> {
            if(a.Constructor.Kind!=HandleKind.MemberReference) return false;
            var m=metadata.GetMemberReference((MemberReferenceHandle)a.Constructor);
            if(m.Parent.Kind!=HandleKind.TypeReference) return false;
            var t=metadata.GetTypeReference((TypeReferenceHandle)m.Parent);
            return metadata.GetString(t.Namespace)=="System" && metadata.GetString(t.Name)=="FlagsAttribute";
        });
        // Publish metadata before discovery: Format calls the metadata intrinsics.
        var values=names.Select(n=>n.Value).ToArray();var labels=names.Select(n=>n.Name).ToArray();
        if(values.Zip(values.Skip(1),(a,b)=>a>b).Any(x=>x)) Array.Sort(values,labels);
        var record=new EnumText(type,null!,values.Zip(labels,(value,name)=>(value,name)).ToArray(),width,signed,flags);
        enumText.Add(type,record);
        return formatting?DiscoverEnumFormatter(record):record;
    }
    private EnumText DiscoverEnumFormatter(EnumText record)
    {
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.EnumFormatting`1");
        if(owner.IsNil)throw new CompilationException("Enum formatting requires the NilFramework collections profile");
        var method=metadata.GetTypeDefinition(owner).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="Format");
        var formatter=Discover(method,context:new GenericContext([record.Type],[]));
        record=record with {Formatter=formatter};enumText[record.Type]=record;return record;
    }
    private RuntimeIntrinsic? EnumTextIntrinsic(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind==HandleKind.MethodDefinition) {
            var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            if(TypeName(method.GetDeclaringType())=="NilFramework.CompilerServices.CompositeFormatting" && metadata.GetString(method.Name)=="FormatValue") {
                var formatSignature=method.DecodeSignature(signatures,null);
                if(formatSignature.Header.IsInstance || formatSignature.GenericParameterCount!=0 || formatSignature.ReturnType!=CliType.String || !formatSignature.ParameterTypes.SequenceEqual(new[]{CliType.Object,CliType.String}))throw new CompilationException("Invalid composite object formatter contract");
                enumObjectString=true;compositeObjectFormats=true;
                return new("ha_enum_object_string",[CliType.Object,CliType.String],CliType.String,Special:"enum_object_string",NullableResult:true);
            }
        }
        if(activeMethod?.Generic.Types is {Length:1} types && types[0].IsEnum) {
            string? accessor=null;
            if(token.Kind==HandleKind.MethodDefinition) {
                var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);
                if(TypeName(method.GetDeclaringType()) is "NilFramework.CompilerServices.EnumFormatting`1" or "NilFramework.CompilerServices.EnumMetadata`1") accessor=metadata.GetString(method.Name);
            } else if(token.Kind==HandleKind.MemberReference) {
                var memberReference=metadata.GetMemberReference((MemberReferenceHandle)token);
                if(memberReference.Parent.Kind==HandleKind.TypeSpecification && ResolveOwner(memberReference.Parent,activeMethod.Generic) is {Definition.IsNil:false} owner && TypeName(owner.Definition) is "NilFramework.CompilerServices.EnumFormatting`1" or "NilFramework.CompilerServices.EnumMetadata`1") {
                    accessor=metadata.GetString(memberReference.Name);
                    if(owner.GenericArguments is not {} arguments || !arguments.SequenceEqual(types))throw new CompilationException("Enum metadata intrinsic owning type mismatch");
                }
            }
            if(accessor is "Bits" or "FromBits" or "Name" or "Value" or "Count" or "Width" or "Signed" or "Flags" or "Fold") {
                var accessorSignature=token.Kind==HandleKind.MethodDefinition?metadata.GetMethodDefinition((MethodDefinitionHandle)token).DecodeSignature(signatures,activeMethod.Generic):metadata.GetMemberReference((MemberReferenceHandle)token).DecodeMethodSignature(signatures,activeMethod.Generic);
                CliType result=accessor switch {"Bits" or "Value"=>CliType.UInt64,"FromBits"=>types[0],"Name"=>CliType.String,"Signed" or "Flags"=>CliType.Boolean,_=>CliType.Int32};
                CliType[] parameters=accessor switch {"Bits"=>[types[0]],"FromBits"=>[CliType.UInt64],"Name" or "Value" or "Fold"=>[CliType.Int32],_=>[]};
                if(accessorSignature.Header.IsInstance || accessorSignature.GenericParameterCount!=0 || accessorSignature.ReturnType!=result || !accessorSignature.ParameterTypes.SequenceEqual(parameters))throw new CompilationException("Invalid enum metadata intrinsic signature: "+accessor);
                var info=RememberEnumText(types[0],formatting:false);string name=accessor;
                if(name=="Fold") { RememberEnumFold(info); return new("ha_enum_fold_"+MetadataTokens.GetRowNumber(types[0].EnumDefinition),[CliType.Int32],CliType.Int32); }
                if(name=="Bits") return new("",[types[0]],CliType.UInt64,Special:"enum_bits");
                if(name=="FromBits")return new("",[CliType.UInt64],types[0],Special:"enum_from_bits");
                if(name=="Name") return new("ha_enum_name_"+MetadataTokens.GetRowNumber(types[0].EnumDefinition),[CliType.Int32],CliType.String);
                if(name=="Value") return new("ha_enum_value_"+MetadataTokens.GetRowNumber(types[0].EnumDefinition),[CliType.Int32],CliType.UInt64,Special:"enum_metadata");
                int? value=name switch {"Count"=>info.Names.Length,"Width"=>info.Width,"Signed"=>info.Signed?1:0,"Flags"=>info.Flags?1:0,_=>null};
                if(value!=null) return new("",[],name is "Signed" or "Flags" ? CliType.Boolean:CliType.Int32,Special:"enum_constant",ExceptionKind:value.Value);
            }
        }
        if(token.Kind!=HandleKind.MemberReference) return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);
        if(member.Parent.Kind!=HandleKind.TypeReference) return null;
        var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if(metadata.GetString(parent.Namespace)=="System" && metadata.GetString(parent.Name)=="Object" && instruction.Op==OpCodes.Call) return null;
        var preceding=activeMethod?.Instructions.LastOrDefault(i=>i.Next==instruction.Offset);
        if(metadata.GetString(parent.Namespace)=="System" && metadata.GetString(parent.Name)=="Object" && preceding?.Op==OpCodes.Constrained && NullableElement(TokenType(preceding))!=null) {
            var nullableType=TokenType(preceding);string methodName=metadata.GetString(member.Name);
            if(methodName is "ToString" or "GetHashCode" or "Equals") {
                ValidateConstrainedIntrinsic(instruction);
                var handle=metadata.GetTypeDefinition(nullableType.Definition).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)==methodName);
                var implementation=Discover(handle,context:TypeContext(nullableType));
                return new(implementation.Symbol,implementation.Arguments,implementation.Signature.ReturnType,Receiver:true,Special:"nullable_instance");
            }
        }
        if(metadata.GetString(member.Name)!="ToString") return null;
        if(metadata.GetString(parent.Namespace)=="System" && metadata.GetString(parent.Name)=="Object" && preceding?.Op==OpCodes.Constrained && TokenType(preceding) is {Kind:TypeKind.ValueType} valueType && !valueType.Definition.IsNil) {
            var request=new DispatchBindingRequest(ExportBindingType(valueType),null,"System.Object.ToString");
            var resolved=bindingResolver==null?null:ResolverCall("constrained ToString "+valueType,()=>bindingResolver.ResolveDispatch(request));
            var legacy=bindingResolver==null?LegacyStringOverride(valueType):null;
            if(legacy!=null) { ValidateConstrainedIntrinsic(instruction); return new(legacy.Symbol,legacy.Arguments,legacy.Signature.ReturnType,Receiver:true,Special:"nullable_instance",NullableResult:true); }
            if(resolved!=null) {
                ValidateConstrainedIntrinsic(instruction);
                var implementation=DiscoverBinding(NormalizeBinding(resolved));
                return new(implementation.Symbol,implementation.Arguments,implementation.Signature.ReturnType,Receiver:true,Special:"nullable_instance",NullableResult:true);
            }
        }
        if(metadata.GetString(parent.Namespace)!="System" || metadata.GetString(parent.Name) is not ("Object" or "Enum")) return null;
        var signature=member.DecodeMethodSignature(signatures,null);
        if(!signature.Header.IsInstance || signature.ReturnType!=CliType.String || signature.ParameterTypes.Length>1 || signature.ParameterTypes.Any(t=>t!=CliType.String)) return null;
        if(preceding?.Op==OpCodes.Constrained && TokenType(preceding) is { IsEnum:true } type) {
            ValidateConstrainedIntrinsic(instruction);
            var info=RememberEnumText(type);
            return new(info.Formatter!.Symbol,new[]{new CliType(TypeKind.ByRef,Element:type,ReadOnly:true)}.Concat(signature.ParameterTypes).ToArray(),CliType.String,Receiver:true,Special:"enum_string");
        }
        enumObjectString=true;
        return new("ha_enum_object_string",new[]{CliType.Object}.Concat(signature.ParameterTypes).ToArray(),CliType.String,Receiver:true,Special:"enum_object_string",NullableResult:true);
    }
    private void ValidateConstrainedIntrinsic(Instruction call)
    {
        var caller=activeMethod!;
        if(caller.Instructions.Any(i=>i.BranchTargets.Contains(call.Offset)) || caller.Regions.Any(r=>r.TryOffset==call.Offset || r.TryOffset+r.TryLength==call.Offset || r.HandlerOffset==call.Offset || r.HandlerOffset+r.HandlerLength==call.Offset || r.Kind==ExceptionRegionKind.Filter && r.FilterOffset==call.Offset))
            throw new CompilationException($"{caller.Name}: control flow or exception boundary cannot split constrained prefix and callvirt at IL_{call.Offset:x4}");
    }
    private void DiscoverEnumStrings()
    {
        if(!enumObjectString) return;
        foreach(var type in boxedValues.Where(t=>t.IsFloat).ToArray())FloatingFormatter(type);
        if(compositeObjectFormats)foreach(var type in boxedValues.Where(t=>t.IsInteger && !t.IsEnum && t.Kind is not (TypeKind.Boolean or TypeKind.Char)).ToArray()) {
            if(objectIntegerFormatters.ContainsKey(type))continue;
            var scalar=type.IsNativeInteger?(type.Kind==TypeKind.NativeInt?(type.Bits==64?CliType.Int64:CliType.Int32):(type.Bits==64?CliType.UInt64:CliType.UInt32)):type;
            objectIntegerFormatters.Add(type,IntegerFormatter(scalar));
        }
        foreach(var type in boxedValues.Where(t=>t.IsEnum).ToArray()) RememberEnumText(type);
        RememberLiteral("True"); RememberLiteral("False");
        RememberLiteral("System.Object");
        FindExceptionTextFormatter();
        foreach(var actual in ReferenceCandidates().ToArray()) {
            if(stringOverrides.ContainsKey(actual)) continue;
            stringOverrides.Add(actual,null);
            var type=actual.Kind==TypeKind.Boxed?actual.Element!:actual;
            if(!type.IsEnum && (type.Kind==TypeKind.Array || !type.Definition.IsNil)) {string text=DisplayTypeName(type);RememberLiteral(text);defaultTypeNames[actual]=text;}
            if(type.IsEnum || type.Definition.IsNil) continue;
            if(bindingResolver==null) {stringOverrides[actual]=LegacyStringOverride(type);continue;}
            var request=new DispatchBindingRequest(ExportBindingType(type),null,"System.Object.ToString");
            var result=ResolverCall("object ToString "+type,()=>bindingResolver!.ResolveDispatch(request));
            if(result!=null) stringOverrides[actual]=DiscoverBinding(NormalizeBinding(result));
        }
    }
    private MethodModel? LegacyStringOverride(CliType type)
    {
        for(var current=type;current!=null && !current.Definition.IsNil;current=Parent(current))
            foreach(var handle in metadata.GetTypeDefinition(current.Definition).GetMethods()) {
                var method=metadata.GetMethodDefinition(handle);
                if(metadata.GetString(method.Name)!="ToString" || (method.Attributes & (System.Reflection.MethodAttributes.Static|System.Reflection.MethodAttributes.Virtual|System.Reflection.MethodAttributes.NewSlot))!=System.Reflection.MethodAttributes.Virtual) continue;
                var signature=method.DecodeSignature(signatures,TypeContext(current));
                if(signature.ReturnType==CliType.String && signature.ParameterTypes.Length==0) return Discover(handle,context:TypeContext(current));
            }
        return null;
    }
    private void EmitEnumStrings(StringBuilder output)
    {
        foreach(var info in enumText.Values) {
            int row=MetadataTokens.GetRowNumber(info.Type.EnumDefinition);
            foreach(bool names in new[]{false,true}) {
                output.AppendLine($"define private {(names?"ptr":"i64")} @ha_enum_{(names?"name":"value")}_{row}(ptr %ctx, i32 %index) {{\nentry:\n  switch i32 %index, label %invalid [");
                for(int i=0;i<info.Names.Length;i++) output.AppendLine($"    i32 {i}, label %item{i}");
                output.AppendLine("  ]");
                for(int i=0;i<info.Names.Length;i++) {
                    var pair=info.Names[i];output.AppendLine($"item{i}:");
                    if(names) output.AppendLine($"  %name{i} = call ptr @ha_string_literal(ptr %ctx, ptr @{literals[pair.Name]}, i32 {pair.Name.Length})\n  ret ptr %name{i}");
                    else output.AppendLine($"  ret i64 {pair.Value}");
                }
                output.AppendLine($"invalid:\n  call void @ha_exception_raise(ptr %ctx, i32 8)\n  ret {(names?"ptr null":"i64 0")}\n}}");
            }
        }
        if(!enumObjectString) return;
        output.AppendLine("define private ptr @ha_enum_object_string(ptr %ctx, ptr %object, ptr %format) {\nentry:");
        int index=0;
        foreach(var info in enumText.Values.Where(i=>boxedValues.Contains(i.Type))) {
            var t=info.Type;output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %object, ptr @{BoxSymbol(t)}_info)\n  %ok{index} = icmp ne i32 %match{index}, 0\n  br i1 %ok{index}, label %hit{index}, label %next{index}\nhit{index}:\n  %address{index} = getelementptr %{BoxSymbol(t)}, ptr %object, i32 0, i32 1\n  %value{index} = load {t.Llvm}, ptr %address{index}, align 4");
            string value=$"%value{index}";
            if(t.Bits!=64) {output.AppendLine($"  %bits{index} = zext i32 {value} to i64");value=$"%bits{index}";}
            output.AppendLine($"  %result{index} = call ptr @{info.Formatter!.Symbol}(ptr %ctx, i64 {value}, ptr %format)\n  ret ptr %result{index}\nnext{index}:");index++;
        }
        output.AppendLine($"  %isstring = call i32 @ha_object_type_equals(ptr %object, ptr @ha_string_type)\n  %string = icmp ne i32 %isstring, 0\n  br i1 %string, label %stringvalue, label %other\nstringvalue:\n  ret ptr %object\nother:");
        foreach(var actual in ReferenceCandidates().Where(t=>stringOverrides.GetValueOrDefault(t)!=null || t.Kind==TypeKind.Boxed && (t.Element!.IsInteger || t.Element.IsFloat) && !t.Element.IsEnum)) {
            var t=actual.Kind==TypeKind.Boxed?actual.Element!:actual;
            output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %object, ptr {TypeInfo(actual)})\n  %ok{index} = icmp ne i32 %match{index}, 0\n  br i1 %ok{index}, label %hit{index}, label %next{index}\nhit{index}:");
            EmitUnsupportedDateFormat(output,t,index);
            if(stringOverrides.GetValueOrDefault(actual) is {} custom) {
                string receiver=actual.Kind==TypeKind.Boxed?EmitBoxedReceiver(output,actual,"%object","string"+index):"%object";
                output.AppendLine($"  %result{index} = call ptr @{custom.Symbol}(ptr %ctx, {custom.Arguments[0].Llvm} {receiver})\n  ret ptr %result{index}");
            } else {
                output.AppendLine($"  %address{index} = getelementptr %{BoxSymbol(t)}, ptr %object, i32 0, i32 1\n  %value{index} = load {t.Llvm}, ptr %address{index}, align 4");
                if(t.IsFloat)output.AppendLine($"  %result{index} = call ptr @{floatingFormatters[t].Symbol}(ptr %ctx,{t.Llvm} %value{index},ptr %format)");
                else {
                if(objectIntegerFormatters.TryGetValue(t,out var formatter)) {
                    output.AppendLine($"  %hasformat{index} = icmp ne ptr %format, null\n  br i1 %hasformat{index}, label %formatted{index}, label %defaultformat{index}\nformatted{index}:\n  %formatted_result{index} = call ptr @{formatter.Symbol}(ptr %ctx, {t.Llvm} %value{index}, ptr %format)\n  ret ptr %formatted_result{index}\ndefaultformat{index}:");
                }
                if(t.Kind==TypeKind.Boolean) {
                    output.AppendLine($"  %condition{index} = icmp ne i32 %value{index}, 0\n  %text{index} = select i1 %condition{index}, ptr @{literals["True"]}, ptr @{literals["False"]}\n  %length{index} = select i1 %condition{index}, i32 4, i32 5\n  %result{index} = call ptr @ha_string_literal(ptr %ctx, ptr %text{index}, i32 %length{index})");
                } else if(t.Kind==TypeKind.Char) output.AppendLine($"  %result{index} = call ptr @ha_string_repeat(ptr %ctx, i32 %value{index}, i32 1)");
                else if(t.Kind is TypeKind.UInt32 or TypeKind.UInt16 or TypeKind.Byte || t.Kind==TypeKind.NativeUInt && t.Bits==32) output.AppendLine($"  %wide{index} = zext i32 %value{index} to i64\n  %result{index} = call ptr @ha_uint64_string(ptr %ctx, i64 %wide{index})");
                else output.AppendLine($"  %result{index} = call ptr @{(t.Kind is TypeKind.UInt64 or TypeKind.NativeUInt?"ha_uint64_string":t.Bits==64?"ha_int64_string":"ha_int32_string")}(ptr %ctx, {t.Llvm} %value{index})");
                }
                output.AppendLine($"  ret ptr %result{index}");
            }
            output.AppendLine($"next{index}:"); index++;
        }
        if(exceptionTextFormatter is {} exceptionFormatter){
            output.AppendLine($"  %isexception = call i32 @ha_object_is(ptr %object, ptr {TypeInfo(CliType.Exception)})\n  %exception = icmp ne i32 %isexception, 0\n  br i1 %exception, label %exceptionvalue, label %afterexception\nexceptionvalue:\n  %exceptiontext = call ptr @{exceptionFormatter.Symbol}(ptr %ctx, ptr %object)\n  ret ptr %exceptiontext\nafterexception:");
        }
        foreach(var (actual,name) in defaultTypeNames.Where(p=>stringOverrides.GetValueOrDefault(p.Key)==null)) {
            output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %object, ptr {TypeInfo(actual)})\n  %ok{index} = icmp ne i32 %match{index}, 0\n  br i1 %ok{index}, label %hit{index}, label %next{index}\nhit{index}:");
            EmitUnsupportedDateFormat(output,actual.Kind==TypeKind.Boxed?actual.Element!:actual,index);
            output.AppendLine($"  %name{index} = call ptr @ha_string_literal(ptr %ctx, ptr @{literals[name]}, i32 {name.Length})\n  ret ptr %name{index}\nnext{index}:");index++;
        }
        output.AppendLine($"  %base = call i32 @ha_object_type_equals(ptr %object, ptr @ha_base_object_info)\n  %isbase = icmp ne i32 %base, 0\n  br i1 %isbase, label %basename, label %unsupported\nbasename:\n  %base_text = call ptr @ha_string_literal(ptr %ctx, ptr @{literals["System.Object"]}, i32 13)\n  ret ptr %base_text\nunsupported:");
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 13)\n  ret ptr null\n}");
    }
    private void EmitUnsupportedDateFormat(StringBuilder output,CliType type,int index)
    {
        if(!compositeObjectFormats || type.Definition.IsNil || TypeName(type.Definition) is not ("System.DateTime" or "System.TimeSpan"))return;
        output.AppendLine($"  %dateformat{index} = icmp ne ptr %format, null\n  br i1 %dateformat{index}, label %dateformat_unsupported{index}, label %dateformat_default{index}\ndateformat_unsupported{index}:\n  call void @ha_exception_raise(ptr %ctx, i32 13)\n  ret ptr null\ndateformat_default{index}:");
    }
}
