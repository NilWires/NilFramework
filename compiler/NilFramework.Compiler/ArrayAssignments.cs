using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool arraySetValue;
    private readonly Dictionary<CliType,MethodModel> arraySetters=[];
    private readonly Dictionary<(CliType Array,CliType Source),MethodModel> arrayAssignments=[];
    private string ArraySetValueRuntime(){arraySetValue=true;return "ha_managed_array_setvalue";}
    private static bool CanSetArrayNumber(CliType source,CliType target)
    {
        if(source==target)return true;
        if(target.IsEnum || !ArrayNumber(source) || !ArrayNumber(target))return false;
        if(source.IsEnum && source.Kind==target.Kind)return true;
        return source.Kind switch {
            TypeKind.SByte=>target.Kind is TypeKind.Int16 or TypeKind.Int32 or TypeKind.Int64 or TypeKind.Single or TypeKind.Double,
            TypeKind.Byte=>target.Kind is TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Char or TypeKind.Int32 or TypeKind.UInt32 or TypeKind.Int64 or TypeKind.UInt64 or TypeKind.Single or TypeKind.Double,
            TypeKind.Int16=>target.Kind is TypeKind.Int32 or TypeKind.Int64 or TypeKind.Single or TypeKind.Double,
            TypeKind.UInt16 or TypeKind.Char=>target.Kind is TypeKind.UInt16 or TypeKind.Char or TypeKind.Int32 or TypeKind.UInt32 or TypeKind.Int64 or TypeKind.UInt64 or TypeKind.Single or TypeKind.Double,
            TypeKind.Int32=>target.Kind is TypeKind.Int32 or TypeKind.Int64 or TypeKind.Single or TypeKind.Double,
            TypeKind.UInt32=>target.Kind is TypeKind.UInt32 or TypeKind.Int64 or TypeKind.UInt64 or TypeKind.Single or TypeKind.Double,
            TypeKind.Int64=>target.Kind is TypeKind.Int64 or TypeKind.Single or TypeKind.Double,
            TypeKind.UInt64=>target.Kind is TypeKind.UInt64 or TypeKind.Single or TypeKind.Double,
            TypeKind.Single=>target.Kind==TypeKind.Double,
            _=>false
        };
    }
    private void DiscoverArrayAssignments()
    {
        if(!arraySetValue)return;
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.ArrayInterfaces`1");
        var conversion=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.ArrayAssignment`2");
        if(owner.IsNil || conversion.IsNil)throw new CompilationException("Array.SetValue requires the array assignment collections profile");
        var setter=metadata.GetTypeDefinition(owner).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="set_UntypedItem");
        var assigned=metadata.GetTypeDefinition(conversion).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="Set");
        bool changed;
        do {
            int count=arraySetters.Count+arrayAssignments.Count;
            foreach(var array in arrays.Keys.ToArray()) {
                var target=array.Element!;
                if(target.IsInteger || target.IsFloat)RememberBox(target);
                if(NullableElement(target) is {} underlying)RememberBox(underlying);
                if(!arraySetters.ContainsKey(array))arraySetters.Add(array,Discover(setter,context:new GenericContext([target],[])));
                foreach(var source in boxedValues.ToArray()) {
                    if(source==target || !CanSetArrayNumber(source,target))continue;
                    var key=(array,source);if(!arrayAssignments.ContainsKey(key))arrayAssignments.Add(key,Discover(assigned,context:new GenericContext([source,target],[])));
                }
            }
            changed=count!=arraySetters.Count+arrayAssignments.Count;
        }while(changed);
    }
    private RuntimeIntrinsic? ArrayAssignmentIntrinsic(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);if(member.Parent.Kind!=HandleKind.TypeSpecification || metadata.GetString(member.Name)!="Convert")return null;
        var owner=metadata.GetTypeSpecification((TypeSpecificationHandle)member.Parent).DecodeSignature(signatures,activeMethod?.Generic);
        if(owner.Definition.IsNil || TypeName(owner.Definition)!="NilFramework.CompilerServices.ArrayAssignment`2" || owner.GenericArguments is not {Length:2} args)return null;
        var signature=member.DecodeMethodSignature(signatures,new GenericContext(args,[]));
        if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=args[1] || !signature.ParameterTypes.SequenceEqual(new[]{args[0]}) || !CanSetArrayNumber(args[0],args[1]))throw new CompilationException("Invalid Array.SetValue numeric helper contract");
        return new("",[args[0]],args[1],Special:"array_convert");
    }
    private void EmitArrayAssignments(StringBuilder output)
    {
        if(!arraySetValue)return;
        output.AppendLine("define private i32 @ha_array_assignment_primitive(ptr %value) {\nentry:");
        int primitive=0;string aggregate="0";
        foreach(var type in boxedValues.Where(t=>t.IsInteger || t.IsFloat)) {
            output.AppendLine($"  %p{primitive} = call i32 @ha_object_type_equals(ptr %value, ptr {TypeInfo(new CliType(TypeKind.Boxed,Element:type))})\n  %r{primitive} = or i32 {aggregate}, %p{primitive}");aggregate="%r"+primitive++;
        }
        output.AppendLine($"  ret i32 {aggregate}\n}}");
        output.AppendLine("define private void @ha_managed_array_setvalue(ptr %ctx, ptr %array, ptr %value, i32 %index) {\nentry:\n  %length = call i32 @ha_sequence_length(ptr %ctx, ptr %array)\n  %valid = icmp ult i32 %index, %length\n  br i1 %valid, label %dispatch, label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx, i32 4)\n  ret void\ndispatch:");
        int i=0;
        foreach(var (key,method) in arrayAssignments) {
            output.AppendLine($"  %array{i} = call i32 @ha_object_type_equals(ptr %array, ptr {TypeInfo(key.Array)})\n  %value{i} = call i32 @ha_object_type_equals(ptr %value, ptr {TypeInfo(new CliType(TypeKind.Boxed,Element:key.Source))})\n  %both{i} = and i32 %array{i}, %value{i}\n  %match{i} = icmp ne i32 %both{i}, 0\n  br i1 %match{i}, label %set{i}, label %next{i}\nset{i}:\n  call void @{method.Symbol}(ptr %ctx, ptr %array, i32 %index, ptr %value)\n  ret void\nnext{i}:");i++;
        }
        foreach(var (array,method) in arraySetters) {
            output.AppendLine($"  %array{i} = call i32 @ha_object_type_equals(ptr %array, ptr {TypeInfo(array)})\n  %match{i} = icmp ne i32 %array{i}, 0\n  br i1 %match{i}, label %set{i}, label %next{i}\nset{i}:");
            var target=array.Element!;
            if(target.IsEnum || NullableElement(target)!=null) {
                var exactTarget=NullableElement(target) ?? target;
                output.AppendLine($"  %nil{i} = icmp eq ptr %value, null\n  %typed{i} = call i32 @ha_object_type_equals(ptr %value, ptr {TypeInfo(new CliType(TypeKind.Boxed,Element:exactTarget))})\n  %exact{i} = icmp ne i32 %typed{i}, 0\n  %valid{i} = or i1 %nil{i}, %exact{i}\n  br i1 %valid{i}, label %store{i}, label %cast{i}\ncast{i}:\n  call void @ha_exception_raise(ptr %ctx, i32 17)\n  ret void\nstore{i}:");
            }
            if(!target.IsEnum && (target.IsInteger || target.IsFloat)) {
                output.AppendLine($"  %primitive{i} = call i32 @ha_array_assignment_primitive(ptr %value)\n  %exact{i} = call i32 @ha_object_type_equals(ptr %value, ptr {TypeInfo(new CliType(TypeKind.Boxed,Element:target))})\n  %notexact{i} = xor i32 %exact{i}, 1\n  %blocked{i} = and i32 %primitive{i}, %notexact{i}\n  %bad{i} = icmp ne i32 %blocked{i}, 0\n  br i1 %bad{i}, label %widen{i}, label %store{i}\nwiden{i}:\n  call void @ha_exception_raise(ptr %ctx, i32 6)\n  ret void\nstore{i}:");
            }
            output.AppendLine($"  call void @{method.Symbol}(ptr %ctx, ptr %array, i32 %index, ptr %value)\n  ret void\nnext{i}:");i++;
        }
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 13)\n  ret void\n}");
    }
}
