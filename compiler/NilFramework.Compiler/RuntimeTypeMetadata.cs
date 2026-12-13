using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private sealed record RuntimeTypeEntry(CliType Type,string Name,string? Namespace,string? FullName,int Flags,int Element,int Underlying);
    private readonly Dictionary<CliType,int> runtimeTypeIds=[];
    private readonly List<RuntimeTypeEntry?> runtimeTypes=[];
    private MethodModel? typeHandleFactory;
    private bool runtimeTypeAssignability;
    private bool runtimeArrayCreation;
    private readonly Dictionary<int,CliType> runtimeArrayFactories=[];
    private bool runtimeArrayFactoriesPrepared;
    private MethodModel? ResolveRuntimeArrayCreation(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);
        if(member.Parent.Kind!=HandleKind.TypeReference || metadata.GetString(member.Name)!="CreateInstance")return null;
        var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if(metadata.GetString(parent.Namespace)!="System" || metadata.GetString(parent.Name)!="Array")return null;
        var requested=member.DecodeMethodSignature(signatures,null);
        if(requested.Header.IsInstance || requested.GenericParameterCount!=0 || requested.ReturnType!=CliType.ArrayBase || requested.ParameterTypes.Length!=2 || requested.ParameterTypes[1]!=CliType.Int32)return null;
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.TypeMetadata");
        if(owner.IsNil)throw new CompilationException("Array.CreateInstance requires the bounded type profile");
        var handle=metadata.GetTypeDefinition(owner).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="CreateArray");
        var signature=metadata.GetMethodDefinition(handle).DecodeSignature(signatures,null);
        if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=CliType.ArrayBase || signature.ParameterTypes.Length!=2 || signature.ParameterTypes[1]!=CliType.Int32 || ProfileTypeName(signature.ParameterTypes[0].Definition)!="System.Type" || requested.ParameterTypes[0]!=signature.ParameterTypes[0])throw new CompilationException("Invalid bounded array creation adapter contract");
        return Discover(handle);
    }
    private string ProfileTypeName(TypeDefinitionHandle handle){var type=metadata.GetTypeDefinition(handle);return NilFramework.Experiments.DotNetTypeSystem.ResolverContext.ProfileContractName(metadata.GetString(type.Namespace),metadata.GetString(type.Name));}
    private MethodModel? ResolveRuntimeTypeMember(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);if(member.Parent.Kind!=HandleKind.TypeReference || metadata.GetString(member.Name)!="get_Name")return null;
        var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);if(metadata.GetString(parent.Namespace)!="System.Reflection" || metadata.GetString(parent.Name)!="MemberInfo")return null;
        // New profiles own MemberInfo and use normal virtual dispatch for Type and method descriptors.
        if(metadata.TypeDefinitions.Any(h=>TypeName(h)=="System.Reflection.MemberInfo"))return null;
        var requested=member.DecodeMethodSignature(signatures,null);if(!requested.Header.IsInstance || requested.ReturnType!=CliType.String || requested.ParameterTypes.Length!=0)throw new CompilationException("Invalid bounded Type.Name contract");
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>ProfileTypeName(h)=="System.Type");if(owner.IsNil)throw new CompilationException("Type.Name requires the bounded type profile");
        var handles=metadata.GetTypeDefinition(owner).GetMethods().Where(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="get_Name").ToArray();
        if(handles.Length!=1)throw new CompilationException("Invalid bounded Type.Name contract");
        var signature=metadata.GetMethodDefinition(handles[0]).DecodeSignature(signatures,null);
        if(!signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=CliType.String || signature.ParameterTypes.Length!=0)throw new CompilationException("Invalid bounded Type.Name contract");
        return Discover(handles[0]);
    }
    private (MethodModel Factory,int Id) TypeTokenFactory(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        CliType type;
        if(token.Kind==HandleKind.TypeReference && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)token).Namespace)=="System" && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)token).Name)=="Void")type=CliType.Void;
        else type=TokenType(instruction);
        ValidateTypeTokenOrigin(instruction);
        if(token.Kind==HandleKind.TypeReference){var reference=metadata.GetTypeReference((TypeReferenceHandle)token);if(metadata.GetString(reference.Namespace)=="System" && (metadata.GetString(reference.Name) is "Delegate" or "RuntimeFieldHandle" || metadata.GetString(reference.Name)=="EventArgs" && !HasOwnedEventArgs()))throw new CompilationException("This erased intrinsic type has no bounded metadata identity");}
        if(!type.Definition.IsNil && metadata.GetTypeDefinition(type.Definition).GetGenericParameters().Count!=0 && type.GenericArguments==null)throw new CompilationException("Open generic type tokens are outside the bounded type profile");
        int id=RememberRuntimeType(type);
        if(typeHandleFactory==null){
            var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.TypeMetadata");
            if(owner.IsNil)throw new CompilationException("Type tokens require the bounded framework type profile");
            var handles=metadata.GetTypeDefinition(owner).GetMethods().Where(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="Handle").ToArray();
            if(handles.Length!=1)throw new CompilationException("Invalid bounded type handle factory contract");
            var signature=metadata.GetMethodDefinition(handles[0]).DecodeSignature(signatures,null);
            if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || !signature.ParameterTypes.SequenceEqual(new[]{CliType.Int32}) || signature.ReturnType.Kind!=TypeKind.ValueType || ProfileTypeName(signature.ReturnType.Definition)!="System.RuntimeTypeHandle")throw new CompilationException("Invalid bounded type handle factory contract");
            var fields=Layout(signature.ReturnType).Fields;
            if(fields.Count!=1 || !fields[0].Type.IsReference || fields[0].Type.Definition.IsNil || ProfileTypeName(fields[0].Type.Definition)!="System.Type")throw new CompilationException("Invalid bounded type handle layout contract");
            typeHandleFactory=Discover(handles[0]);
        }
        return(typeHandleFactory,id);
    }
    private int RememberRuntimeType(CliType type)
    {
        bool IntrinsicHandle(CliType candidate)=>candidate.Kind==TypeKind.DataHandle || candidate.Element!=null && IntrinsicHandle(candidate.Element) || candidate.GenericArguments!=null && candidate.GenericArguments.Any(IntrinsicHandle);
        if(IntrinsicHandle(type))throw new CompilationException("Intrinsic field handles are outside the bounded type metadata profile");
        if(type.Definition.IsNil && type.GenericArguments is {Length:>0})throw new CompilationException("Constructed intrinsic type metadata is outside the bounded profile");
        if(runtimeTypeIds.TryGetValue(type,out int known))return known;
        if(runtimeTypes.Count>=256)throw new CompilationException("Bounded type metadata budget exceeded (256)");
        int id=runtimeTypes.Count;runtimeTypeIds.Add(type,id);runtimeTypes.Add(null);
        bool array=type.Kind==TypeKind.Array,nullable=NullableElement(type)!=null;
        int element=array?RememberRuntimeType(type.Element!):-1;
        int underlying=nullable?RememberRuntimeType(type.GenericArguments![0]):type.IsEnum?RememberRuntimeType(type with{Token=0}):-1;
        bool generic=type.GenericArguments is {Length:>0};
        int flags=(type.IsEnum || type.IsInteger || type.IsFloat || type.Kind is TypeKind.ValueType or TypeKind.Void?1:0) |
            (!type.IsEnum && (type.IsInteger || type.IsFloat || type.Kind==TypeKind.Void)?2:0) | (type.IsEnum?4:0) | (type==CliType.Disposable || !type.Definition.IsNil && IsInterface(type.Definition)?8:0) | (array?16:0) | (generic?32:0) | (nullable?64:0) | (type.IsInteger && !type.IsNativeInteger && type.Kind!=TypeKind.Boolean?128:0);
        string name,ns;string? full;
        if(array){var child=runtimeTypes[element]!;name=child.Name+"[]";ns=child.Namespace??"";full=child.FullName==null?null:child.FullName+"[]";}
        else if(!type.Definition.IsNil && ProfileTypeName(type.Definition) is "System.Type" or "System.RuntimeTypeHandle"){
            full=ProfileTypeName(type.Definition);ns="System";name=full[7..];
        }
        else if(type.IsEnum || !type.Definition.IsNil){
            var definition=type.IsEnum?type.EnumDefinition:type.Definition;
            var def=metadata.GetTypeDefinition(definition);name=metadata.GetString(def.Name);var top=def;
            while(!top.GetDeclaringType().IsNil)top=metadata.GetTypeDefinition(top.GetDeclaringType());
            ns=metadata.GetString(top.Namespace);full=generic?null:DisplayTypeName(type);
        }else{ns=type==CliType.PinCallback?"System.Device.Gpio":"System";name=type==CliType.Disposable?"IDisposable":type==CliType.Action?"Action":type==CliType.PinCallback?"PinChangeEventHandler":type.Kind switch{TypeKind.NativeInt=>"IntPtr",TypeKind.NativeUInt=>"UIntPtr",TypeKind.Reference=>"Object",TypeKind.Exception=>ExceptionTypes.Name(type.Token),TypeKind.ValueTypeBase=>"ValueType",TypeKind.EnumBase=>"Enum",TypeKind.ArrayBase=>"Array",_=>type.Kind.ToString()};full=ns+"."+name;}
        RememberLiteral(name);if(ns.Length!=0)RememberLiteral(ns);if(full!=null)RememberLiteral(full);
        runtimeTypes[id]=new(type,name,ns.Length==0?null:ns,full,flags,element,underlying);return id;
    }
    private RuntimeIntrinsic? RuntimeTypeIntrinsic(Instruction instruction)
    {
        RuntimeIntrinsic Handle(string name,MethodSignature<CliType> sig,CliType own){
            bool wrap=name=="get_TypeHandle";
            if(sig.GenericParameterCount!=0 || sig.ParameterTypes.Length!=(wrap?0:1))throw new CompilationException("Invalid bounded type handle intrinsic contract");
            var handle=wrap?sig.ReturnType:sig.ParameterTypes[0];
            if(!own.IsReference || handle.Kind!=TypeKind.ValueType || ProfileTypeName(handle.Definition)!="System.RuntimeTypeHandle" || (wrap?!sig.Header.IsInstance:sig.Header.IsInstance || sig.ReturnType!=own))throw new CompilationException("Invalid bounded type handle intrinsic contract");
            var fields=Layout(handle).Fields;if(fields.Count!=1 || fields[0].Type!=own)throw new CompilationException("Invalid bounded type handle layout contract");
            return new("",wrap?[own]:[handle],wrap?handle:own,Receiver:wrap,Special:wrap?"type_metadata_wrap":"type_metadata_unwrap",NullableResult:!wrap);
        }
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind==HandleKind.MemberReference){
            var member=metadata.GetMemberReference((MemberReferenceHandle)token);string memberName=metadata.GetString(member.Name);
            if(member.Parent.Kind==HandleKind.TypeReference && memberName is "GetTypeFromHandle" or "get_TypeHandle"){
                var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
                if(metadata.GetString(parent.Namespace)=="System" && metadata.GetString(parent.Name)=="Type")return Handle(memberName,member.DecodeMethodSignature(signatures,null),signatures.GetTypeFromReference(metadata,(TypeReferenceHandle)member.Parent,(byte)SignatureTypeKind.Class));
            }
            return null;
        }
        if(token.Kind!=HandleKind.MethodDefinition)return null;
        var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        if(ProfileTypeName(method.GetDeclaringType())=="System.Type" && metadata.GetString(method.Name)=="op_Implicit"){
            var identitySignature=method.DecodeSignature(signatures,null);var own=DefinedType(method.GetDeclaringType());
            if(identitySignature.Header.IsInstance || identitySignature.ReturnType!=own || !identitySignature.ParameterTypes.SequenceEqual(new[]{own}))throw new CompilationException("Invalid bounded canonical type identity contract");
            return new("",[own],own,Special:"type_metadata_identity",NullableResult:true);
        }
        if(ProfileTypeName(method.GetDeclaringType())=="System.Type" && metadata.GetString(method.Name) is "GetTypeFromHandle" or "get_TypeHandle"){
            return Handle(metadata.GetString(method.Name),method.DecodeSignature(signatures,null),DefinedType(method.GetDeclaringType()));
        }
        if(TypeName(method.GetDeclaringType())!="NilFramework.CompilerServices.TypeMetadata")return null;
        string name=metadata.GetString(method.Name);
        if(name=="NewArray"){
            var creation=method.DecodeSignature(signatures,null);
            if(creation.Header.IsInstance || creation.GenericParameterCount!=0 || creation.ReturnType!=CliType.ArrayBase || !creation.ParameterTypes.SequenceEqual(new[]{CliType.Int32,CliType.Int32}))throw new CompilationException("Invalid bounded array creation contract");
            runtimeArrayCreation=true;
            return new("ha_type_metadata_NewArray",[CliType.Int32,CliType.Int32],CliType.ArrayBase,Special:"type_metadata_array_new");
        }
        if(name is not ("Count" or "Name" or "Namespace" or "FullName" or "Flags" or "Element" or "Underlying" or "Assignable" or "Code"))return null;
        var signature=method.DecodeSignature(signatures,null);bool text=name is "Name" or "Namespace" or "FullName";
        if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=(text?CliType.String:name=="Assignable"?CliType.Boolean:CliType.Int32) || !signature.ParameterTypes.SequenceEqual(name=="Count"?Array.Empty<CliType>():name=="Assignable"?new[]{CliType.Int32,CliType.Int32}:new[]{CliType.Int32}))throw new CompilationException("Invalid bounded type metadata intrinsic contract");
        if(name=="Assignable")runtimeTypeAssignability=true;
        return new("ha_type_metadata_"+name,signature.ParameterTypes.ToArray(),signature.ReturnType,Special:"type_metadata_"+name,NullableResult:text);
    }
    private void EmitRuntimeTypeMetadata(StringBuilder output)
    {
        if(runtimeArrayCreation){
            output.AppendLine("define private ptr @ha_type_metadata_NewArray(ptr %ctx,i32 %id,i32 %length) {\nentry:\n  switch i32 %id,label %invalid [");
            foreach(var pair in runtimeArrayFactories)output.AppendLine($"    i32 {pair.Key},label %item{pair.Key}");
            output.AppendLine("  ]");
            foreach(var pair in runtimeArrayFactories)output.AppendLine($"item{pair.Key}:\n  %array{pair.Key} = call ptr @ha_array_new(ptr %ctx,ptr {TypeInfo(pair.Value)},i32 %length)\n  ret ptr %array{pair.Key}");
            output.AppendLine("invalid:\n  call void @ha_exception_raise(ptr %ctx,i32 13)\n  ret ptr null\n}");
        }
        if(runtimeTypes.Count==0)return;
        if(runtimeTypeAssignability){
        output.AppendLine("define private i32 @ha_type_metadata_Assignable(ptr %ctx,i32 %target,i32 %source) {\nentry:\n  %left = zext i32 %target to i64\n  %right = zext i32 %source to i64\n  %high = shl i64 %left,32\n  %key = or i64 %high,%right\n  switch i64 %key,label %no [");
        for(int target=0;target<runtimeTypes.Count;target++)for(int source=0;source<runtimeTypes.Count;source++){
            var expected=runtimeTypes[target]!.Type;var actual=runtimeTypes[source]!.Type;
            bool match=RuntimeTypeAssignable(expected,actual);
            if(match)output.AppendLine($"    i64 {((ulong)target<<32)|(uint)source},label %yes");
        }
        output.AppendLine("  ]\nyes:\n  ret i32 1\nno:\n  ret i32 0\n}");
        }
        foreach(string name in new[]{"Count","Name","Namespace","FullName","Flags","Element","Underlying","Code"}){
            bool text=name is "Name" or "Namespace" or "FullName";string result=text?"ptr":"i32";
            output.AppendLine($"define private {result} @ha_type_metadata_{name}(ptr %ctx{(name=="Count"?"":",i32 %id")}) {{\nentry:");
            if(name=="Count"){output.AppendLine($"  ret i32 {runtimeTypes.Count}\n}}");continue;}
            output.AppendLine("  switch i32 %id,label %invalid [");for(int i=0;i<runtimeTypes.Count;i++)output.AppendLine($"    i32 {i},label %item{i}");output.AppendLine("  ]");
            for(int i=0;i<runtimeTypes.Count;i++){
                var info=runtimeTypes[i]!;output.AppendLine($"item{i}:");
                if(text){string? value=name=="Name"?info.Name:name=="Namespace"?info.Namespace:info.FullName;
                    if(value==null)output.AppendLine("  ret ptr null");else output.AppendLine($"  %value{i} = call ptr @ha_string_literal(ptr %ctx,ptr @{literals[value]},i32 {value.Length})\n  ret ptr %value{i}");
                }else output.AppendLine($"  ret i32 {(name=="Flags"?info.Flags:name=="Element"?info.Element:name=="Code"?RuntimeTypeCode(info.Type):info.Underlying)}");
            }
            output.AppendLine($"invalid:\n  call void @ha_exception_raise(ptr %ctx,i32 8)\n  ret {result} {(text?"null":"0")}\n}}");
        }
    }
    private int RuntimeTypeCode(CliType type)=>type.Kind switch{
        TypeKind.Boolean=>3,TypeKind.Char=>4,TypeKind.SByte=>5,TypeKind.Byte=>6,TypeKind.Int16=>7,TypeKind.UInt16=>8,
        TypeKind.Int32=>9,TypeKind.UInt32=>10,TypeKind.Int64=>11,TypeKind.UInt64=>12,TypeKind.Single=>13,TypeKind.Double=>14,TypeKind.String=>18,
        TypeKind.ValueType when !type.Definition.IsNil && ProfileTypeName(type.Definition)=="System.DateTime"=>16,
        _=>1
    };
    private void PrepareRuntimeArrayCreation()
    {
        if(!runtimeArrayCreation || runtimeArrayFactoriesPrepared)return;
        // Freeze the program's reachable metadata before array-copy/get/set
        // helpers introduce their own implementation types. Those helpers must
        // not recursively become new dynamic-array construction requests.
        runtimeArrayFactoriesPrepared=true;
        foreach(var pair in runtimeTypeIds.ToArray()){
            var type=pair.Key;
            if(type.Kind==TypeKind.Void)continue;
            if(runtimeArrayFactories.ContainsKey(pair.Value))continue;
            var array=new CliType(TypeKind.Array,Element:type);
            RememberArrayTypes(array);
            if(type.Kind==TypeKind.ValueType)Layout(type);
            runtimeArrayFactories.Add(pair.Value,array);
        }
    }
    private bool RuntimeTypeAssignable(CliType expected,CliType actual)
    {
        if(expected==actual || NullableElement(expected)==actual)return true;
        if(!expected.Definition.IsNil && IsInterface(expected.Definition)){
            string name=TypeName(expected.Definition);
            if((actual.IsInteger || actual.IsFloat || actual==CliType.String) && name=="System.IComparable")return true;
            if(!actual.IsEnum && (actual.IsInteger || actual.IsFloat || actual==CliType.String) && name is "System.IComparable`1" or "System.IEquatable`1" && expected.GenericArguments is {Length:1} args && args[0]==actual)return true;
            if((actual.Kind is TypeKind.Array or TypeKind.Delegate || actual==CliType.ArrayBase || actual==CliType.String) && name=="System.ICloneable")return true;
            if(actual==CliType.ArrayBase && name is "System.Collections.IEnumerable" or "System.Collections.ICollection" or "System.Collections.IList")return true;
            if(actual==CliType.String && (name=="System.Collections.IEnumerable" || name=="System.Collections.Generic.IEnumerable`1" && expected.GenericArguments is {Length:1} chars && chars[0]==CliType.Char))return true;
        }
        return expected.IsReference && Accepts(expected,actual.IsReference?actual:new CliType(TypeKind.Boxed,Element:actual));
    }
}
