using System.Text;
namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private RuntimeIntrinsic? NullableCompareIntrinsic(Instruction instruction)
    {
        var token=System.Reflection.Metadata.Ecma335.MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind!=System.Reflection.Metadata.HandleKind.MemberReference) return null;
        var member=metadata.GetMemberReference((System.Reflection.Metadata.MemberReferenceHandle)token);
        if(member.Parent.Kind!=System.Reflection.Metadata.HandleKind.TypeSpecification || metadata.GetString(member.Name)!="Compare") return null;
        var owner=ResolveOwner(member.Parent,activeMethod?.Generic ?? GenericContext.Empty);
        if(owner.Definition.IsNil || TypeName(owner.Definition) is not ("NilFramework.CompilerServices.NullableComparison`1" or "NilFramework.CompilerServices.ComparisonServices`1") || owner.GenericArguments is not {Length:1} args) return null;
        var element=args[0];
        return element.IsInteger || element.IsFloat ? new("",[element,element],CliType.Int32,Special:"nullable_compare") : null;
    }
    internal CliType? NullableElement(CliType type) => type.Kind == TypeKind.ValueType && !type.Definition.IsNil &&
        metadata.GetString(metadata.GetTypeDefinition(type.Definition).Namespace) == "System" &&
        metadata.GetString(metadata.GetTypeDefinition(type.Definition).Name) == "Nullable`1" &&
        type.GenericArguments is { Length: 1 } args ? args[0] : null;
    private readonly HashSet<CliType> nullableBoxes = [];
    private void EmitNullableHelpers(StringBuilder output)
    {
        foreach (var type in nullableBoxes) {
            var element = NullableElement(type)!;
            var fields = Layout(type).Fields;
            int has = fields.Single(f => f.Name == "hasValue").Index, value = fields.Single(f => f.Name == "value").Index;
            output.AppendLine($"define private ptr @ha_nullable_box_{type.Symbol}(ptr %ctx, {type.Llvm} %input) {{\nentry:\n  %has = extractvalue {type.Llvm} %input, {has}\n  %present = icmp ne i32 %has, 0\n  br i1 %present, label %box, label %empty\nempty:\n  ret ptr null\nbox:\n  %object = call ptr @ha_alloc(ptr %ctx, ptr @{BoxSymbol(element)}_info)\n  %ok = icmp ne ptr %object, null\n  br i1 %ok, label %store, label %failed\nfailed:\n  call void @ha_exception_raise_status(ptr %ctx, i32 0)\n  ret ptr null\nstore:\n  %payload = extractvalue {type.Llvm} %input, {value}\n  %address = getelementptr %{BoxSymbol(element)}, ptr %object, i32 0, i32 1\n  store {element.Llvm} %payload, ptr %address, align {pointerBits / 8}\n  ret ptr %object\n}}");
            output.AppendLine($"define private {type.Llvm} @ha_nullable_unbox_{type.Symbol}(ptr %ctx, ptr %object) {{\nentry:\n  %empty = icmp eq ptr %object, null\n  br i1 %empty, label %zero, label %unbox\nzero:\n  ret {type.Llvm} zeroinitializer\nunbox:\n  %address = call ptr @{UnboxFunction(element)}(ptr %ctx, ptr %object, ptr {TypeInfo(element)})\n  %ok = icmp ne ptr %address, null\n  br i1 %ok, label %load, label %zero\nload:\n  %payload = load {element.Llvm}, ptr %address, align {pointerBits / 8}\n  %first = insertvalue {type.Llvm} zeroinitializer, i32 1, {has}\n  %result = insertvalue {type.Llvm} %first, {element.Llvm} %payload, {value}\n  ret {type.Llvm} %result\n}}");
        }
    }
}
