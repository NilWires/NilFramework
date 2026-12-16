// System.Threading.Interlocked on 32-bit integers.
//
// Increment, Decrement, Exchange and CompareExchange with a "ref int" location are not calls in the generated
// code: the emitter (LlvmEmitter.cs) turns each into one LLVM atomic instruction (atomicrmw or cmpxchg) on the
// address of the location. This file recognises the calls and checks their signatures. The generic
// CompareExchange<T> on object references is recognised in DelegateIntrinsics.cs.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Recognises a call of Interlocked.Increment, Decrement, Exchange or CompareExchange and returns an
    /// intrinsic without a runtime function, whose Special value "interlocked_" + method name selects the
    /// inline expansion. Returns null for other callees; throws when one of the four names is used with a
    /// signature other than the Int32 one.
    /// </summary>
    private RuntimeIntrinsic? InterlockedIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        MethodSignature<CliType> signature;
        string name;
        // The Interlocked class may be defined in the compiled assembly (a method definition) ...
        if (token.Kind == HandleKind.MethodDefinition)
        {
            var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            if (TypeName(method.GetDeclaringType()) != "System.Threading.Interlocked")
                return null;
            signature = method.DecodeSignature(signatures, null);
            name = metadata.GetString(method.Name);
        }
        // ... or referenced from another assembly (a member reference of a type reference).
        else if (token.Kind == HandleKind.MemberReference)
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)token);
            if (member.Parent.Kind != HandleKind.TypeReference)
                return null;
            var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (
                metadata.GetString(owner.Namespace) != "System.Threading"
                || metadata.GetString(owner.Name) != "Interlocked"
            )
                return null;
            signature = member.DecodeMethodSignature(signatures, null);
            name = metadata.GetString(member.Name);
        }
        else
            return null;
        if (name is not ("Increment" or "Decrement" or "Exchange" or "CompareExchange"))
            return null;
        // The expected number of parameters: CompareExchange(ref location, value, comparand),
        // Exchange(ref location, value), Increment(ref location) and Decrement(ref location).
        int expectedParameters =
            name == "CompareExchange" ? 3
            : name == "Exchange" ? 2
            : 1;
        var parameterTypes = signature.ParameterTypes.ToArray();
        // The method must be static and non-generic, return int, take a writable "ref int" first and only int
        // values after it.
        if (
            signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != CliType.Int32
            || parameterTypes.Length != expectedParameters
            || !parameterTypes[0].IsByRef
            || parameterTypes[0].ReadOnly
            || parameterTypes[0].Element != CliType.Int32
            || parameterTypes.Skip(1).Any(parameterType => parameterType != CliType.Int32)
        )
            throw new CompilationException("Interlocked requires the mutable Int32 reference profile");
        return new("", parameterTypes, CliType.Int32, Special: "interlocked_" + name);
    }
}
