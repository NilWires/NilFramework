// Generated type-test functions for isinst, castclass and similar checks.
//
// A test against a class is answered by the runtime function ha_object_is, which follows the base_type links of
// the type descriptors. Tests
// against the types handled here (interfaces, arrays, delegates, System.Array, System.ValueType, System.Enum,
// System.IDisposable) are answered by a generated function instead. The compiler knows every concrete type an
// object can have, so for each tested type it emits a function `ha_is_<name>(object)` that compares the object's
// exact runtime type with each concrete type that is assignable to the tested one.
//
// Code that needs such a test adds the type to interfaceTests and calls InterfaceTestSymbol; EmitInterfaceTests
// writes the functions when the module is emitted.
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>The types for which a test function has been requested and will be emitted.</summary>
    private readonly HashSet<CliType> interfaceTests = [];

    /// <summary>
    /// Whether a type test against <paramref name="type"/> uses a generated function: System.Array, any array
    /// or delegate type, System.ValueType, System.Enum, System.IDisposable, or an interface defined in the
    /// assembly.
    /// </summary>
    private bool InterfaceTest(CliType type) =>
        type == CliType.ArrayBase
        || type.Kind is TypeKind.Array or TypeKind.Delegate
        || type == CliType.ValueTypeBase
        || type == CliType.EnumBase
        || type == CliType.Disposable
        || (!type.Definition.IsNil && IsInterface(type.Definition));

    /// <summary>
    /// Name of the generated test function for <paramref name="type"/>. Its LLVM signature is
    /// i32 (ptr object) and it returns non-zero when the object is of a type assignable to
    /// <paramref name="type"/>. The caller must also add the type to <see cref="interfaceTests"/>.
    /// </summary>
    private string InterfaceTestSymbol(CliType type) => "ha_is_" + InterfaceTestName(type);

    /// <summary>The part of the test function's name that identifies the tested type.</summary>
    private string InterfaceTestName(CliType type)
    {
        if (type == CliType.ArrayBase)
            return "array";
        // An array type is named by its descriptor.
        if (type.Kind == TypeKind.Array)
            return arrays[type];
        // A built-in delegate (Action, PinChangeEventHandler) is distinguished by its Token; a delegate defined
        // in the assembly by the name of its descriptor.
        if (type.Kind == TypeKind.Delegate)
            return type.Definition.IsNil ? "builtin_delegate_" + type.Token : DelegateDescriptor(type);
        if (type == CliType.ValueTypeBase)
            return "valuetype";
        if (type == CliType.EnumBase)
            return "enum";
        if (type == CliType.Disposable)
            return "disposable";
        // An interface defined in the assembly.
        return type.Symbol;
    }

    /// <summary>
    /// Emits the test function of every type in <see cref="interfaceTests"/>. Each function ORs together one
    /// exact-type comparison per assignable concrete type. A null object yields 0, because the runtime's
    /// ha_object_type_equals reports no match for null.
    /// </summary>
    private void EmitInterfaceTests(StringBuilder output)
    {
        foreach (var type in interfaceTests)
        {
            output.AppendLine($"define i32 @{InterfaceTestSymbol(type)}(ptr %object) {{\nentry:");
            // i numbers the comparisons; result names the value accumulated so far, starting at constant 0.
            int i = 0;
            string result = "0";
            // The concrete types an object could have. For a delegate test only delegate types are relevant,
            // and ReferenceCandidates does not list them; for the rest: classes, boxed values and arrays.
            var candidates =
                type.Kind == TypeKind.Delegate
                    ? signatures.DelegateInstances.Append(CliType.Action).Append(CliType.PinCallback)
                    : ReferenceCandidates();
            foreach (var actual in candidates.Where(candidate => Accepts(type, candidate)))
            {
                output.AppendLine(
                    $"  %match{i} = call i32 @ha_object_type_equals(ptr %object, ptr {TypeInfo(actual)})\n  %result{i} = or i32 {result}, %match{i}"
                );
                result = "%result" + i++;
            }
            output.AppendLine($"  ret i32 {result}\n}}");
        }
    }
}
