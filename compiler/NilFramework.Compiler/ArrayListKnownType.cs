// ArrayList.ToArray(typeof(T)) with a type that is written at the call site.
//
// The general ArrayList.ToArray(Type) of the framework (framework/collections/ArrayList.cs) creates the result
// through type metadata (TypeMetadata.CreateArray) and copies with Array.Copy, both of which dispatch on run-time
// types. When the argument is a typeof(T) immediately before the call, the element type is known at compile time,
// and the call is directed to the framework's generic ArrayList.ToArrayKnown<T>(Type) instantiated for T.
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Recognizes the instruction sequence <c>ldtoken T; call Type.GetTypeFromHandle; call[virt]
    /// ArrayList.ToArray(Type)</c>, given its last instruction, and returns an intrinsic that calls
    /// <c>ToArrayKnown</c> instantiated for T with the same receiver and argument. Returns null whenever a
    /// condition for the replacement is not met; the call is then compiled as written.
    /// </summary>
    private RuntimeIntrinsic? ArrayListKnownTypeIntrinsic(Instruction instruction)
    {
        if (activeMethod == null || instruction.Op != OpCodes.Call && instruction.Op != OpCodes.Callvirt)
            return null;
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // Find the definition of System.Collections.ArrayList in this assembly and the name of the called method.
        // The call may name the method directly (a definition, when the caller is framework code) or through
        // a reference to the reference library's ArrayList.
        TypeDefinitionHandle owner = default;
        string name;
        if (token.Kind == HandleKind.MethodDefinition)
        {
            var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            owner = method.GetDeclaringType();
            name = metadata.GetString(method.Name);
        }
        else if (token.Kind == HandleKind.MemberReference)
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)token);
            name = metadata.GetString(member.Name);
            if (member.Parent.Kind != HandleKind.TypeReference)
                return null;
            var type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (
                metadata.GetString(type.Namespace) != "System.Collections"
                || metadata.GetString(type.Name) != "ArrayList"
            )
                return null;
            owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
                TypeName(typeHandle) == "System.Collections.ArrayList"
            );
        }
        else
            return null;
        if (owner.IsNil || TypeName(owner) != "System.Collections.ArrayList" || name != "ToArray")
            return null;
        // Only the overload Array ToArray(Type) qualifies, with Type being the framework's own Type class.
        var requested =
            token.Kind == HandleKind.MethodDefinition
                ? metadata.GetMethodDefinition((MethodDefinitionHandle)token).DecodeSignature(signatures, null)
                : metadata.GetMemberReference((MemberReferenceHandle)token).DecodeMethodSignature(signatures, null);
        if (
            !requested.Header.IsInstance
            || requested.GenericParameterCount != 0
            || requested.ReturnType != CliType.ArrayBase
            || requested.ParameterTypes.Length != 1
            || requested.ParameterTypes[0].Definition.IsNil
            || ProfileTypeName(requested.ParameterTypes[0].Definition) != "System.Type"
        )
            return null;
        // The instruction immediately before the ToArray call has to be the call of Type.GetTypeFromHandle
        // that typeof compiles to.
        var handleCall = activeMethod.Instructions.LastOrDefault(other => other.Next == instruction.Offset);
        if (handleCall == null || handleCall.Op != OpCodes.Call)
            return null;
        // If a branch can enter between the instructions, the Type argument may come from elsewhere.
        if (
            activeMethod.Instructions.Any(other =>
                other.BranchTargets.Contains(instruction.Offset) || other.BranchTargets.Contains(handleCall.Offset)
            )
        )
            return null;
        // Identify the method handleCall calls: its name and the full name of its declaring type, again either
        // through a reference or as a definition in this assembly.
        var handleToken = MetadataTokens.EntityHandle(handleCall.Operand);
        string handleName,
            handleOwner;
        if (handleToken.Kind == HandleKind.MemberReference)
        {
            var method = metadata.GetMemberReference((MemberReferenceHandle)handleToken);
            handleName = metadata.GetString(method.Name);
            if (method.Parent.Kind != HandleKind.TypeReference)
                return null;
            var type = metadata.GetTypeReference((TypeReferenceHandle)method.Parent);
            handleOwner = metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name);
        }
        else if (handleToken.Kind == HandleKind.MethodDefinition)
        {
            var method = metadata.GetMethodDefinition((MethodDefinitionHandle)handleToken);
            handleName = metadata.GetString(method.Name);
            handleOwner = ProfileTypeName(method.GetDeclaringType());
        }
        else
            return null;
        if (handleName != "GetTypeFromHandle" || handleOwner != "System.Type")
            return null;
        // The instruction before that has to be the ldtoken whose operand is the T of typeof(T).
        var tokenLoad = activeMethod.Instructions.LastOrDefault(other => other.Next == handleCall.Offset);
        if (tokenLoad == null || tokenLoad.Op != OpCodes.Ldtoken)
            return null;
        // Conservatively preserve every virtual override, including subclasses that
        // discovery has not reached yet. Direct base calls do not dispatch virtually.
        // The test: for a callvirt, give up if any other type of the assembly declares a virtual method named
        // ToArray that has a first parameter (a parameter row with sequence number 1).
        if (
            instruction.Op == OpCodes.Callvirt
            && metadata
                .TypeDefinitions.Where(typeHandle => typeHandle != owner)
                .SelectMany(typeHandle => metadata.GetTypeDefinition(typeHandle).GetMethods())
                .Any(methodHandle =>
                {
                    var methodDefinition = metadata.GetMethodDefinition(methodHandle);
                    return metadata.GetString(methodDefinition.Name) == "ToArray"
                        && (methodDefinition.Attributes & MethodAttributes.Virtual) != 0
                        && methodDefinition
                            .GetParameters()
                            .Any(parameterHandle => metadata.GetParameter(parameterHandle).SequenceNumber == 1);
                })
        )
            return null;
        var helper = metadata
            .GetTypeDefinition(owner)
            .GetMethods()
            .SingleOrDefault(methodHandle =>
                metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "ToArrayKnown"
            );
        if (helper.IsNil)
            return null;
        // typeof(void) cannot be an element type; leave that call to the general path.
        var elementToken = MetadataTokens.EntityHandle(tokenLoad.Operand);
        if (elementToken.Kind == HandleKind.TypeReference)
        {
            var type = metadata.GetTypeReference((TypeReferenceHandle)elementToken);
            if (metadata.GetString(type.Namespace) == "System" && metadata.GetString(type.Name) == "Void")
                return null;
        }
        // Instantiate ToArrayKnown<element> (the second list of a GenericContext holds the type arguments of
        // a generic method) and check that it is an instance method taking the same Type parameter.
        var element = TokenType(tokenLoad);
        var implementation = Discover(helper, context: new GenericContext([], [element]));
        if (
            implementation.IsStatic
            || implementation.Signature.ReturnType != CliType.ArrayBase
            || !implementation.Arguments.SequenceEqual(new[] { DefinedType(owner), requested.ParameterTypes[0] })
        )
            throw new CompilationException("Invalid known-type ArrayList helper contract");
        // The "runtime function" of this intrinsic is the compiled managed method itself. The Type argument is
        // still evaluated and passed; the helper only checks it for null.
        return new(implementation.Symbol, implementation.Arguments, CliType.ArrayBase, Receiver: true);
    }
}
