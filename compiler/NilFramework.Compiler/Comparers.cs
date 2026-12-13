using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool objectEnumComparison;
    private RuntimeIntrinsic? ObjectEnumComparisonIntrinsic(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        string? name=null;TypeDefinitionHandle owner=default;
        if(token.Kind==HandleKind.MethodDefinition){var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);name=metadata.GetString(method.Name);owner=method.GetDeclaringType();}
        if(token.Kind==HandleKind.MemberReference){var member=metadata.GetMemberReference((MemberReferenceHandle)token);name=metadata.GetString(member.Name);if(member.Parent.Kind==HandleKind.TypeDefinition)owner=(TypeDefinitionHandle)member.Parent;}
        if(owner.IsNil || name!="TryEnum" || TypeName(owner)!="NilFramework.CompilerServices.ObjectComparison")return null;
        if(token.Kind!=HandleKind.MethodDefinition)throw new CompilationException("Boxed enum comparison requires a local method definition");
        var definition=metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        var signature=definition.DecodeSignature(signatures,null);
        if((definition.Attributes & System.Reflection.MethodAttributes.Static)==0 || signature.GenericParameterCount!=0 ||
            signature.ReturnType!=CliType.Boolean || !signature.ParameterTypes.SequenceEqual(new[]{CliType.Object,CliType.Object,new CliType(TypeKind.ByRef,Element:CliType.Int32)}))
            throw new CompilationException("Invalid boxed enum comparison intrinsic signature");
        objectEnumComparison=true;
        return new("ha_compare_boxed_enums",[CliType.Object,CliType.Object,new(TypeKind.ByRef,Element:CliType.Int32)],CliType.Boolean,Special:"numeric_enum_compare");
    }
    private MethodModel? ResolveNullableOrder(Instruction instruction,MethodModel caller)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind!=HandleKind.MemberReference)return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);
        if(metadata.GetString(member.Name)!="Compare" || member.Parent.Kind!=HandleKind.TypeSpecification)return null;
        var owner=ResolveOwner(member.Parent,caller.Generic);
        if(owner.Definition.IsNil || TypeName(owner.Definition)!="NilFramework.CompilerServices.ComparisonServices`1" || owner.GenericArguments is not {Length:1} args)return null;
        CliType element=args[0];string helperName;
        if(NullableElement(element) is {} underlying){element=underlying;helperName="NullableOrder`1";}
        else if(element==CliType.String)helperName="StringOrder";
        else {
            var comparable=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="System.IComparable`1");
            if(comparable.IsNil)return null;
            var contract=signatures.Construct(DefinedType(comparable),[element]);
            if(!Accepts(contract,element.Kind==TypeKind.ValueType?new(TypeKind.Boxed,Element:element):element))return null;
            helperName=element.Kind==TypeKind.ValueType?"ComparableValueOrder`1":"ComparableReferenceOrder`1";
        }
        var helper=metadata.TypeDefinitions.First(h=>TypeName(h)=="NilFramework.CompilerServices."+helperName);
        var method=metadata.GetTypeDefinition(helper).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="Compare");
        return Discover(method,context:new GenericContext(helperName=="StringOrder"?[]:[element],[]));
    }
    private void EmitObjectEnumComparison(StringBuilder output)
    {
        if(!objectEnumComparison)return;
        output.AppendLine("define private i32 @ha_compare_boxed_enums(ptr %ctx, ptr %left, ptr %right, { ptr, ptr } %result) {\nentry:\n  %address = extractvalue { ptr, ptr } %result, 0\n  store i32 0, ptr %address, align 4");
        int index=0;
        foreach(var type in boxedValues.Where(t=>t.IsEnum)) {
            string comparison=UnsignedArrayNumber(type)?"u":"s";
            output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %left, ptr {TypeInfo(new(TypeKind.Boxed,Element:type))})\n  %hit{index} = icmp ne i32 %match{index}, 0\n  br i1 %hit{index}, label %right{index}, label %next{index}\nright{index}:\n  %other{index} = call i32 @ha_object_type_equals(ptr %right, ptr {TypeInfo(new(TypeKind.Boxed,Element:type))})\n  %valid{index} = icmp ne i32 %other{index}, 0\n  br i1 %valid{index}, label %values{index}, label %invalid\nvalues{index}:\n  %lp{index} = getelementptr %{BoxSymbol(type)}, ptr %left, i32 0, i32 1\n  %rp{index} = getelementptr %{BoxSymbol(type)}, ptr %right, i32 0, i32 1\n  %a{index} = load {type.Llvm}, ptr %lp{index}, align 4\n  %b{index} = load {type.Llvm}, ptr %rp{index}, align 4\n  %lt{index} = icmp {comparison}lt {type.Llvm} %a{index}, %b{index}\n  %gt{index} = icmp {comparison}gt {type.Llvm} %a{index}, %b{index}\n  %positive{index} = select i1 %gt{index}, i32 1, i32 0\n  %order{index} = select i1 %lt{index}, i32 -1, i32 %positive{index}\n  store i32 %order{index}, ptr %address, align 4\n  ret i32 1\nnext{index}:");index++;
        }
        output.AppendLine("  ret i32 0\ninvalid:\n  call void @ha_exception_raise(ptr %ctx, i32 6)\n  ret i32 1\n}");
    }
}
