// The intrinsic for System.Object.MemberwiseClone().
//
// System.Object is a built-in type without method bodies in the compiled assembly, so a call to MemberwiseClone
// is bound to the native helper hex_object_clone (framework/native/object_clone.c), which allocates an object of
// the same runtime type and copies the payload. Called from the intrinsic lookup in Sequences.cs.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Set when the program calls MemberwiseClone; the emitter then declares @hex_object_clone in the module.
    /// </summary>
    private bool memberwiseClone;

    /// <summary>
    /// Recognizes a call to System.Object.MemberwiseClone() and maps it to the native clone helper.
    /// </summary>
    /// <returns>
    /// Null when the instruction is something else. Otherwise an intrinsic that calls hex_object_clone with the
    /// receiver as its only argument and returns the copy as Object.
    /// </returns>
    /// <exception cref="CompilationException">The referenced method has another signature.</exception>
    private RuntimeIntrinsic? MemberwiseCloneIntrinsic(Instruction instruction)
    {
        // The call is a MemberRef named "MemberwiseClone" whose parent is the type reference System.Object.
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference || metadata.GetString(member.Name) != "MemberwiseClone")
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(owner.Namespace) != "System" || metadata.GetString(owner.Name) != "Object")
            return null;
        // Required shape: instance, non-generic, no parameters, returns object.
        var signature = member.DecodeMethodSignature(signatures, null);
        if (
            !signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ParameterTypes.Length != 0
            || signature.ReturnType != CliType.Object
        )
            throw new CompilationException("Invalid MemberwiseClone contract");
        memberwiseClone = true;
        return new("hex_object_clone", [CliType.Object], CliType.Object, Receiver: true);
    }
}
