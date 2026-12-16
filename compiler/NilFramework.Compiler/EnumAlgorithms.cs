// Generic System.Enum methods: Enum.GetNames<TEnum>(), GetValues<TEnum>(), GetName<TEnum>(value),
// IsDefined<TEnum>(value), Parse<TEnum>(...) and TryParse<TEnum>(...).
//
// A call whose type argument is a known enum is redirected to the method of the same name on the C# helper class
// NilFramework.CompilerServices.EnumMetadata`1 instantiated over that enum. ResolveEnumAlgorithm is called from
// ResolveMethod (Generics.cs).
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Redirects a call to a generic System.Enum method to the matching EnumMetadata`1 method.</summary>
    /// <param name="instruction">The call instruction.</param>
    /// <param name="caller">The calling method. Its generic context closes the type argument when the call site uses
    /// a type parameter of the caller.</param>
    /// <returns>The discovered helper method, or null when the instruction is not such a call.</returns>
    private MethodModel? ResolveEnumAlgorithm(Instruction instruction, MethodModel caller)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // A call to a generic method is encoded as a method specification that wraps a member reference.
        if (token.Kind != HandleKind.MethodSpecification)
            return null;
        var spec = metadata.GetMethodSpecification((MethodSpecificationHandle)token);
        if (spec.Method.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)spec.Method);
        if (member.Parent.Kind != HandleKind.TypeReference)
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        string name = metadata.GetString(member.Name);
        if (
            metadata.GetString(owner.Namespace) != "System"
            || metadata.GetString(owner.Name) != "Enum"
            || name is not ("GetNames" or "GetValues" or "GetName" or "IsDefined" or "Parse" or "TryParse")
        )
            return null;
        // The type arguments of the call, resolved in the caller's generic context. There must be exactly one and it
        // must be an enum.
        var arguments = spec.DecodeSignature(signatures, caller.Generic).ToArray();
        if (arguments.Length != 1 || !arguments[0].IsEnum)
            throw new CompilationException("Generic Enum APIs require a closed enum type");
        var helper = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.EnumMetadata`1"
        );
        if (helper.IsNil)
            throw new CompilationException("Enum metadata APIs require the collections profile");
        // The signature of the called method with the enum substituted for its type parameter, and the same enum as
        // the type argument of the helper class.
        var requested = member.DecodeMethodSignature(signatures, new GenericContext([], arguments));
        var context = new GenericContext(arguments, []);
        // Pick the static helper overload whose substituted signature equals the requested one.
        foreach (var method in metadata.GetTypeDefinition(helper).GetMethods())
        {
            var definition = metadata.GetMethodDefinition(method);
            if (metadata.GetString(definition.Name) != name)
                continue;
            var signature = definition.DecodeSignature(signatures, context);
            if (
                !signature.Header.IsInstance
                && signature.ReturnType == requested.ReturnType
                && signature.ParameterTypes.SequenceEqual(requested.ParameterTypes)
            )
                return Discover(method, context: context);
        }
        throw new CompilationException("Unsupported generic Enum overload: " + name);
    }
}
