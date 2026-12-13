using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private MethodModel? ResolveIntegerParse(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference) return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        string operation = metadata.GetString(member.Name);
        if (member.Parent.Kind != HandleKind.TypeReference || operation is not ("Parse" or "TryParse")) return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(owner.Namespace) != "System") return null;
        string name = metadata.GetString(owner.Name);
        CliType? type = name switch {
            "Byte" => CliType.Byte, "SByte" => CliType.SByte,
            "Int16" => CliType.Int16, "UInt16" => CliType.UInt16,
            "Int32" => CliType.Int32, "UInt32" => CliType.UInt32,
            "Int64" => CliType.Int64, "UInt64" => CliType.UInt64, _ => null
        };
        if (type == null) return null;
        bool attempt = operation == "TryParse";
        var requested = member.DecodeMethodSignature(signatures, null);
        var parameters = attempt ? new[] { CliType.String, new CliType(TypeKind.ByRef, Element: type) } : new[] { CliType.String };
        if (requested.Header.IsInstance || requested.GenericParameterCount != 0 || requested.ReturnType != (attempt ? CliType.Boolean : type) || !requested.ParameterTypes.SequenceEqual(parameters)) return null;
        var helper = metadata.TypeDefinitions.FirstOrDefault(h => TypeName(h) == "NilFramework.CompilerServices.IntegerParse");
        if (helper.IsNil) throw new CompilationException("Integer parsing requires the framework numeric profile");
        var candidates = metadata.GetTypeDefinition(helper).GetMethods().Where(h => metadata.GetString(metadata.GetMethodDefinition(h).Name) == operation + name).ToArray();
        if (candidates.Length != 1) throw new CompilationException("Invalid integer parser contract");
        var definition = metadata.GetMethodDefinition(candidates[0]);
        var actual = definition.DecodeSignature(signatures, null);
        if (actual.Header.IsInstance || actual.GenericParameterCount != 0 || actual.ReturnType != requested.ReturnType || !actual.ParameterTypes.SequenceEqual(parameters)) throw new CompilationException("Invalid integer parser signature");
        return Discover(candidates[0]);
    }
}
