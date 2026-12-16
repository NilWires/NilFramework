// Formatted text for the fixed-width integer types: ToString(string format) on Byte, SByte, Int16, UInt16, Int32,
// UInt32, Int64 and UInt64.
//
// The formatting is done by C# helper methods named Format<Kind> (FormatInt32, FormatByte and so on) in the framework
// class NilFramework.CompilerServices.IntegerFormat. The parameterless ToString() is not handled in this file.
//
// IntegerFormatIntrinsic is called from Intrinsic (Sequences.cs), ResolveIntegerFormat from ResolveMethod
// (Generics.cs) and IntegerFormatter also from DiscoverEnumStrings (EnumFormatting.cs).
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Finds and discovers the IntegerFormat helper for an integer type: the single method named "Format"
    /// followed by the name of the type's kind, with the shape static string F(value, string format).</summary>
    /// <param name="type">One of the eight fixed-width integer types.</param>
    private MethodModel IntegerFormatter(CliType type)
    {
        var helper = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.IntegerFormat"
        );
        if (helper.IsNil)
            throw new CompilationException("Integer text requires the framework formatting profile");
        var candidates = metadata
            .GetTypeDefinition(helper)
            .GetMethods()
            .Where(methodHandle =>
                metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Format" + type.Kind
            )
            .ToArray();
        if (candidates.Length != 1)
            throw new CompilationException("Invalid integer formatter contract");
        var definition = metadata.GetMethodDefinition(candidates[0]);
        var actual = definition.DecodeSignature(signatures, null);
        if (
            (definition.Attributes & MethodAttributes.Static) == 0
            || actual.GenericParameterCount != 0
            || actual.ReturnType != CliType.String
            || !actual.ParameterTypes.SequenceEqual(new[] { type, CliType.String })
        )
            throw new CompilationException("Invalid integer formatter signature");
        return Discover(candidates[0]);
    }

    /// <summary>Recognises ToString(string) on a fixed-width integer type and returns an intrinsic that calls the
    /// matching IntegerFormat helper. Returns null for any other instruction.</summary>
    private RuntimeIntrinsic? IntegerFormatIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference || metadata.GetString(member.Name) != "ToString")
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(owner.Namespace) != "System")
            return null;
        string name = metadata.GetString(owner.Name);
        // The integer type named by the parent of the member reference, or null for any other System type.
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
        // Only the overload string ToString(string) is handled.
        var requested = member.DecodeMethodSignature(signatures, null);
        if (
            !requested.Header.IsInstance
            || requested.GenericParameterCount != 0
            || requested.ReturnType != CliType.String
            || !requested.ParameterTypes.SequenceEqual(new[] { CliType.String })
        )
            return null;
        // Reuse the byref scalar load + managed string helper lowering. No native ABI.
        return new(
            IntegerFormatter(type).Symbol,
            [new CliType(TypeKind.ByRef, Element: type, ReadOnly: true), CliType.String],
            CliType.String,
            Receiver: true,
            Special: "scalar_string"
        );
    }

    /// <summary>Redirects EnumFormatting`1.FormatValue(value, format) to the IntegerFormat helper when the type
    /// argument is a fixed-width integer that is not an enum.</summary>
    /// <param name="instruction">The call instruction.</param>
    /// <param name="caller">The calling method, whose generic context closes the owner type of the call.</param>
    /// <returns>The helper method, or null when the instruction is not such a call.</returns>
    private MethodModel? ResolveIntegerFormat(Instruction instruction, MethodModel caller)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeSpecification || metadata.GetString(member.Name) != "FormatValue")
            return null;
        // The generic instantiation the method is called on, closed in the caller's generic context.
        var owner = ResolveOwner(member.Parent, caller.Generic);
        if (
            owner.Definition.IsNil
            || TypeName(owner.Definition) != "NilFramework.CompilerServices.EnumFormatting`1"
            || owner.GenericArguments is not { Length: 1 } typeArguments
            || typeArguments[0].IsEnum
        )
            return null;
        var type = typeArguments[0];
        if (
            type.Kind
            is not (
                TypeKind.Byte
                or TypeKind.SByte
                or TypeKind.Int16
                or TypeKind.UInt16
                or TypeKind.Int32
                or TypeKind.UInt32
                or TypeKind.Int64
                or TypeKind.UInt64
            )
        )
            return null;
        var signature = member.DecodeMethodSignature(signatures, new GenericContext(typeArguments, []));
        if (
            signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != CliType.String
            || !signature.ParameterTypes.SequenceEqual(new[] { type, CliType.String })
        )
            throw new CompilationException("Invalid generic integer formatter contract");
        return IntegerFormatter(type);
    }
}
