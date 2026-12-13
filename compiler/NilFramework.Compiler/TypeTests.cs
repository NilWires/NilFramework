using System.Text;
namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private readonly HashSet<CliType> interfaceTests = [];
    private bool InterfaceTest(CliType type) => type==CliType.ArrayBase || type.Kind is TypeKind.Array or TypeKind.Delegate || type == CliType.ValueTypeBase || type == CliType.EnumBase || type == CliType.Disposable || (!type.Definition.IsNil && IsInterface(type.Definition));
    private string InterfaceTestSymbol(CliType type) => "ha_is_" + (type==CliType.ArrayBase ? "array" : type.Kind==TypeKind.Array ? arrays[type] : type.Kind==TypeKind.Delegate ? type.Definition.IsNil?"builtin_delegate_"+type.Token:DelegateDescriptor(type) : type == CliType.ValueTypeBase ? "valuetype" : type == CliType.EnumBase ? "enum" : type == CliType.Disposable ? "disposable" : type.Symbol);
    private void EmitInterfaceTests(StringBuilder output)
    {
        foreach (var type in interfaceTests) {
            output.AppendLine($"define i32 @{InterfaceTestSymbol(type)}(ptr %object) {{\nentry:");
            int i=0; string result="0";
            var candidates=type.Kind==TypeKind.Delegate ? signatures.DelegateInstances.Append(CliType.Action).Append(CliType.PinCallback) : ReferenceCandidates();
            foreach (var actual in candidates.Where(t => Accepts(type,t))) {
                output.AppendLine($"  %match{i} = call i32 @ha_object_type_equals(ptr %object, ptr {TypeInfo(actual)})\n  %result{i} = or i32 {result}, %match{i}"); result="%result"+i++;
            }
            output.AppendLine($"  ret i32 {result}\n}}");
        }
    }
}
