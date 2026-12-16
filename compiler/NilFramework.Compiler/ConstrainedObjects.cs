// Constrained calls of the System.Object virtual methods: Equals, GetHashCode and ToString.
//
// The IL sequence "constrained. T" + "callvirt System.Object::M" calls M on a location of type T through a
// managed pointer to it. The C# compiler emits it when M is called on a struct, a primitive value or a value of
// a generic parameter type; once generics are instantiated, T is a concrete type. ConstrainedObjectIntrinsic
// decides, for a concrete T, how the call is carried out:
//   - T is a struct of the assembly that overrides M: call the override directly with the pointer, no boxing;
//   - T is a reference type: load the reference and call the generated object-level implementation;
//   - any other value type: box a copy of the value and call the generated object-level implementation.
// Constrained calls of interface methods are in ConstrainedCalls.cs and those of IDisposable.Dispose on structs
// in Disposal.cs.
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Recognises a constrained callvirt of Object.Equals(object), Object.GetHashCode() or Object.ToString()
    /// (also when named through System.ValueType) in the active method and returns the function that implements
    /// it; returns null for any other instruction and for ToString on an enum.
    /// </summary>
    private RuntimeIntrinsic? ConstrainedObjectIntrinsic(Instruction instruction)
    {
        if (activeMethod == null || instruction.Op != OpCodes.Callvirt)
            return null;
        // The instruction that ends where this one starts; it must be the constrained. prefix.
        var previous = activeMethod.Instructions.LastOrDefault(candidate => candidate.Next == instruction.Offset);
        if (previous?.Op != OpCodes.Constrained)
            return null;
        // The callee must be a member reference to System.Object or System.ValueType.
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference)
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (
            metadata.GetString(owner.Namespace) != "System"
            || metadata.GetString(owner.Name) is not ("Object" or "ValueType")
        )
            return null;
        string name = metadata.GetString(member.Name);
        if (name is not ("Equals" or "GetHashCode" or "ToString"))
            return null;
        var signature = member.DecodeMethodSignature(signatures, null);
        // Accept only the exact shapes bool Equals(object), int GetHashCode() and string ToString().
        if (
            !signature.Header.IsInstance
            || (
                name == "Equals"
                    ? !signature.ParameterTypes.SequenceEqual(new[] { CliType.Object })
                        || signature.ReturnType != CliType.Boolean
                    : signature.ParameterTypes.Length != 0
                        || signature.ReturnType != (name == "ToString" ? CliType.String : CliType.Int32)
            )
        )
            return null;
        // The type T named by the constrained. prefix.
        var constrainedType = TokenType(previous);
        // ToString on an enum is left to the enum formatting code (EnumFormatting.cs).
        if (constrainedType.IsEnum && name == "ToString")
            return null;
        // The prefix and the call are compiled as one unit, so no branch target or exception region boundary
        // may fall between them.
        ValidateConstrainedIntrinsic(instruction);
        // bool and floating-point ToString have dedicated implementations.
        if (constrainedType == CliType.Boolean && name == "ToString")
            return BooleanString();
        if (constrainedType.IsFloat && name == "ToString")
            return FloatingString(constrainedType);
        // A struct of the assembly: find its override of the method, if it has one.
        if (constrainedType.Kind == TypeKind.ValueType && !constrainedType.Definition.IsNil)
        {
            // With a second resolver, ask it which method System.Object.<name> dispatches to on this type; a
            // null answer means the struct does not override the method. Without one, use the compiler's own
            // lookup of the override.
            var request = new DispatchBindingRequest(ExportBindingType(constrainedType), null, "System.Object." + name);
            var binding =
                bindingResolver == null
                    ? null
                    : ResolverCall("constrained " + name, () => bindingResolver.ResolveDispatch(request));
            var implementation =
                binding == null
                    ? (
                        bindingResolver == null
                            ? (
                                name == "ToString"
                                    ? LegacyStringOverride(constrainedType)
                                    : LegacyEqualityOverride(constrainedType, name == "GetHashCode")
                            )
                            : null
                    )
                    : DiscoverBinding(NormalizeBinding(binding));
            // The override is called directly. "constrained_local" tells the emitter to pass the managed
            // pointer as the receiver without boxing, so the method works on the original value.
            if (implementation != null)
                return new(
                    implementation.Symbol,
                    implementation.Arguments,
                    implementation.Signature.ReturnType,
                    Receiver: true,
                    Special: "constrained_local",
                    NullableResult: name == "ToString"
                );
        }
        // No override to call directly: use the object-level implementation, which needs an object. A value
        // is boxed for the call, so the box type of T must be emitted.
        if (!constrainedType.IsReference)
            RememberBox(constrainedType);
        // The generated function to call: the ToString dispatcher of EnumFormatting.cs, or the Equals
        // or GetHashCode implementation of ObjectEquality.cs. Setting the flag requests its emission.
        string implementationSymbol;
        if (name == "ToString")
        {
            enumObjectString = true;
            implementationSymbol = "ha_enum_object_string";
        }
        else
        {
            needsObjectEquality = true;
            implementationSymbol = name == "Equals" ? "ha_object_equals_instance" : "ha_object_hash";
        }
        // The first argument is the read-only managed pointer to T that the constrained call supplies. The
        // Special value tells the emitter how to turn it into an object: "constrained_reference" loads the
        // reference stored at the pointer; "constrained_box" allocates a box and copies the value into it.
        return new(
            implementationSymbol,
            new[] { new CliType(TypeKind.ByRef, Element: constrainedType, ReadOnly: true) }
                .Concat(signature.ParameterTypes)
                .ToArray(),
            signature.ReturnType,
            Receiver: true,
            Special: constrainedType.IsReference ? "constrained_reference" : "constrained_box",
            NullableResult: name == "ToString"
        );
    }
}
