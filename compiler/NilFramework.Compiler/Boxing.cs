using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private readonly HashSet<CliType> boxedValues=[];
    internal static bool Boxable(CliType type) => type.IsInteger || type.IsFloat || type.Kind==TypeKind.ValueType;
    private static string ValueSymbol(CliType type) => type.IsEnum ? "ha_enum_"+System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(type.EnumDefinition) : type.Kind==TypeKind.ValueType ? type.Symbol : "ha_value_"+type.Kind;
    private static string BoxSymbol(CliType type) => "ha_box_"+ValueSymbol(type);
    private string UnboxFunction(CliType type) => type.IsInteger && boxedValues.Any(t=>t.IsEnum && t.Kind==type.Kind) ? "ha_unbox_enum_"+type.Kind : "ha_unbox";
    private void RememberBox(CliType type)
    {
        if (NullableElement(type) is { } element) {
            Layout(type); nullableBoxes.Add(type); RememberBox(element); return;
        }
        if (type.IsReference) return; // box !!T is an identity operation for a concrete reference T.
        if (!Boxable(type)) throw new CompilationException("Unsupported boxing type");
        if (IsByRefLike(type)) throw new CompilationException("Ref-like values cannot be boxed");
        if (type.Kind==TypeKind.ValueType) Layout(type);
        boxedValues.Add(type);
    }
    private bool IsByRefLike(CliType type)
    {
        if (type.Definition.IsNil) return false;
        foreach (var handle in metadata.GetTypeDefinition(type.Definition).GetCustomAttributes()) {
            var attribute=metadata.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind!=System.Reflection.Metadata.HandleKind.MemberReference) continue;
            var constructor=metadata.GetMemberReference((System.Reflection.Metadata.MemberReferenceHandle)attribute.Constructor);
            if (constructor.Parent.Kind!=System.Reflection.Metadata.HandleKind.TypeReference) continue;
            var owner=metadata.GetTypeReference((System.Reflection.Metadata.TypeReferenceHandle)constructor.Parent);
            if (metadata.GetString(owner.Namespace)=="System.Runtime.CompilerServices" && metadata.GetString(owner.Name)=="IsByRefLikeAttribute") return true;
        }
        return false;
    }
    private IEnumerable<CliType> ReferenceCandidates() => layouts.Values.Where(l => !l.Interface && !l.ValueType && (metadata.GetTypeDefinition(l.Handle).Attributes & System.Reflection.TypeAttributes.Abstract)==0).Select(l => l.Type).Concat(boxedValues.Select(t => new CliType(TypeKind.Boxed,Element:t))).Concat(arrays.Keys);
    private string EmitBoxedReceiver(StringBuilder output,CliType type,string receiver,string id)
    {
        output.AppendLine($"  %boxdata_{id} = getelementptr %{BoxSymbol(type.Element!)}, ptr {receiver}, i32 0, i32 1\n  %boxpair_{id} = insertvalue {{ ptr, ptr }} zeroinitializer, ptr %boxdata_{id}, 0\n  %boxthis_{id} = insertvalue {{ ptr, ptr }} %boxpair_{id}, ptr {receiver}, 1");
        return "%boxthis_"+id;
    }
    private void EmitBoxingGlobals(StringBuilder output)
    {
        output.AppendLine("declare ptr @ha_unbox(ptr, ptr, ptr)");
        foreach (var type in boxedValues) {
            if (type.Kind!=TypeKind.ValueType) output.AppendLine($"@{ValueSymbol(type)}_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 {type.Bits/8}, i32 0, ptr null, i32 4, i32 0, ptr null }}");
            string symbol=BoxSymbol(type);
            output.AppendLine($"%{symbol} = type {{ ptr, {type.Llvm} }}");
            var paths=type.Kind==TypeKind.ValueType ? ReferencePaths(Layout(type)).Select(p => new[] {1}.Concat(p).ToArray()).ToArray() : [];
            if (paths.Length!=0) output.AppendLine($"@{symbol}_refs = private constant [{paths.Length} x i32] [{string.Join(", ",paths.Select(path => $"i32 ptrtoint (ptr getelementptr (%{symbol}, ptr null, i32 0, {string.Join(", ",path.Select(i => "i32 "+i))}) to i32)"))}]");
            output.AppendLine($"@{symbol}_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 ptrtoint (ptr getelementptr (%{symbol}, ptr null, i32 1) to i32), i32 {paths.Length}, ptr {(paths.Length==0 ? "null" : "@"+symbol+"_refs")}, i32 6, i32 ptrtoint (ptr getelementptr (%{symbol}, ptr null, i32 0, i32 1) to i32), ptr {TypeInfo(type)} }}");
        }
        foreach(var kind in boxedValues.Where(t=>t.IsEnum).Select(t=>t.Kind).Distinct()) {
            output.AppendLine($"define private ptr @ha_unbox_enum_{kind}(ptr %ctx, ptr %object, ptr %expected) {{\nentry:");
            int index=0;
            foreach(var candidate in boxedValues.Where(t=>t.Kind==kind)) {
                output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %object, ptr @{BoxSymbol(candidate)}_info)\n  %ok{index} = icmp ne i32 %match{index}, 0\n  br i1 %ok{index}, label %found{index}, label %next{index}\nfound{index}:");
                output.AppendLine($"  %value{index} = call ptr @ha_unbox(ptr %ctx, ptr %object, ptr {TypeInfo(candidate)})\n  ret ptr %value{index}\nnext{index}:");
                index++;
            }
            output.AppendLine("  %fallback = call ptr @ha_unbox(ptr %ctx, ptr %object, ptr %expected)\n  ret ptr %fallback\n}");
        }
        EmitNullableHelpers(output);
    }
}
