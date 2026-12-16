// Parsing of the fixed-width integer types: T.Parse(string) and T.TryParse(string, out T) for Byte, SByte, Int16,
// UInt16, Int32, UInt32, Int64 and UInt64.
//
// Calls are redirected to C# helper methods named Parse<Type> and TryParse<Type> (ParseInt32, TryParseByte and so on)
// in the framework class NilFramework.CompilerServices.IntegerParse. ResolveIntegerParse is called from ResolveMethod
// (Generics.cs).
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Redirects an integer Parse or TryParse call to the IntegerParse helper of the same shape.</summary>
    /// <returns>The discovered helper method. Null when the instruction is not such a call or uses an overload other
    /// than Parse(string) and TryParse(string, out T).</returns>
    private MethodModel? ResolveIntegerParse(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        // "Parse" or "TryParse".
        string operation = metadata.GetString(member.Name);
        if (member.Parent.Kind != HandleKind.TypeReference || operation is not ("Parse" or "TryParse"))
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(owner.Namespace) != "System")
            return null;
        string name = metadata.GetString(owner.Name);
        // The integer type that declares the called method, or null for any other System type.
        CliType? type = name switch
        {
            "Byte" => CliType.Byte,
            "SByte" => CliType.SByte,
            "Int16" => CliType.Int16,
            "UInt16" => CliType.UInt16,
            "Int32" => CliType.Int32,
            "UInt32" => CliType.UInt32,
            "Int64" => CliType.Int64,
            "UInt64" => CliType.UInt64,
            _ => null,
        };
        if (type == null)
            return null;
        // The one supported overload of each operation.
        bool isTryParse = operation == "TryParse";
        var requested = member.DecodeMethodSignature(signatures, null);
        var parameters = isTryParse
            ? new[] { CliType.String, new CliType(TypeKind.ByRef, Element: type) }
            : new[] { CliType.String };
        if (
            requested.Header.IsInstance
            || requested.GenericParameterCount != 0
            || requested.ReturnType != (isTryParse ? CliType.Boolean : type)
            || !requested.ParameterTypes.SequenceEqual(parameters)
        )
            return null;
        // The helper is named after the operation and the type. It must exist exactly once and have the requested
        // signature.
        var helper = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.IntegerParse"
        );
        if (helper.IsNil)
            throw new CompilationException("Integer parsing requires the framework numeric profile");
        var candidates = metadata
            .GetTypeDefinition(helper)
            .GetMethods()
            .Where(methodHandle =>
                metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == operation + name
            )
            .ToArray();
        if (candidates.Length != 1)
            throw new CompilationException("Invalid integer parser contract");
        var definition = metadata.GetMethodDefinition(candidates[0]);
        var actual = definition.DecodeSignature(signatures, null);
        if (
            actual.Header.IsInstance
            || actual.GenericParameterCount != 0
            || actual.ReturnType != requested.ReturnType
            || !actual.ParameterTypes.SequenceEqual(parameters)
        )
            throw new CompilationException("Invalid integer parser signature");
        return Discover(candidates[0]);
    }
}
