// Equals(T) and CompareTo(T) called on a value of a primitive numeric type T (Byte, SByte, Int16, UInt16, Int32,
// UInt32, Int64, UInt64, Single or Double), for example x.CompareTo(y) with two int values.
//
// The call is replaced by comparison instructions that the method emitter (LlvmEmitter.cs) writes inline for the
// Special tags "primitive_equals" and "primitive_compare". PrimitiveComparisonIntrinsic is called from Intrinsic
// (Sequences.cs).
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Recognises the instance methods Equals(T) and CompareTo(T) of a primitive numeric type T whose
    /// parameter has that same type. Returns null for anything else, including the overloads that take
    /// object.</summary>
    /// <returns>An intrinsic whose first argument is the receiver by read-only address and whose second argument is
    /// the value to compare with.</returns>
    private RuntimeIntrinsic? PrimitiveComparisonIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        string name = metadata.GetString(member.Name);
        if (member.Parent.Kind != HandleKind.TypeReference || name is not ("Equals" or "CompareTo"))
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(owner.Namespace) != "System")
            return null;
        // The primitive type that declares the method, or null when the parent is any other System type.
        CliType? type = metadata.GetString(owner.Name) switch
        {
            "Byte" => CliType.Byte,
            "SByte" => CliType.SByte,
            "Int16" => CliType.Int16,
            "UInt16" => CliType.UInt16,
            "Int32" => CliType.Int32,
            "UInt32" => CliType.UInt32,
            "Int64" => CliType.Int64,
            "UInt64" => CliType.UInt64,
            "Single" => CliType.Single,
            "Double" => CliType.Double,
            _ => null,
        };
        if (type == null)
            return null;
        // Only bool Equals(T) and int CompareTo(T), with T the declaring type, are replaced.
        var signature = member.DecodeMethodSignature(signatures, null);
        var result = name == "Equals" ? CliType.Boolean : CliType.Int32;
        if (
            !signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != result
            || !signature.ParameterTypes.SequenceEqual(new[] { type })
        )
            return null;
        return new(
            "",
            new[] { new CliType(TypeKind.ByRef, Element: type, ReadOnly: true), type },
            result,
            Receiver: true,
            Special: name == "Equals" ? "primitive_equals" : "primitive_compare"
        );
    }
}
