// String operations that the framework implements in C#: String.Compare and CompareOrdinal, String.Format, and the
// instance methods StartsWith, EndsWith, Contains, IndexOf, LastIndexOf, IndexOfAny, Replace, CompareTo, Split, Trim,
// TrimStart, TrimEnd, ToLower, ToUpper, ToLowerInvariant and ToUpperInvariant.
//
// A call is replaced by a direct call to a static helper method in NilFramework.CompilerServices.StringAlgorithms
// (CompositeFormatting for String.Format) that has the same signature. StringAlgorithmIntrinsic is the first check
// made by Intrinsic (Sequences.cs).
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Recognises a call to one of the System.String members named in the file header and returns an
    /// intrinsic that calls the framework helper. Returns null when the instruction is not such a call or uses an
    /// overload this method does not handle; the other checks of Intrinsic then look at the call.</summary>
    private RuntimeIntrinsic? StringAlgorithmIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (!IsStringType(member.Parent))
            return null;
        string name = metadata.GetString(member.Name);
        // Static String.Compare(string, string) and String.CompareOrdinal(string, string). Both go to
        // StringAlgorithms.CompareOrdinal, so Compare is an ordinal comparison here.
        if (name is "Compare" or "CompareOrdinal")
        {
            var signature = member.DecodeMethodSignature(signatures, null);
            if (
                signature.Header.IsInstance
                || signature.GenericParameterCount != 0
                || signature.ReturnType != CliType.Int32
                || !signature.ParameterTypes.SequenceEqual(new[] { CliType.String, CliType.String })
            )
                return null;
            var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
                TypeName(typeHandle) == "NilFramework.CompilerServices.StringAlgorithms"
            );
            if (owner.IsNil)
                throw new CompilationException("String comparison requires the framework ordinal string profile");
            var method = metadata
                .GetTypeDefinition(owner)
                .GetMethods()
                .Single(methodHandle =>
                    metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "CompareOrdinal"
                );
            return new(
                Discover(method).Symbol,
                [CliType.String, CliType.String],
                CliType.Int32,
                Special: "string_algorithm"
            );
        }
        // Static String.Format(string, ...): redirected to the CompositeFormatting.Format overload with the same
        // parameters.
        if (name == "Format")
        {
            var signature = member.DecodeMethodSignature(signatures, null);
            var parameterTypes = signature.ParameterTypes.ToArray();
            if (
                signature.Header.IsInstance
                || signature.GenericParameterCount != 0
                || signature.ReturnType != CliType.String
                || parameterTypes.Length < 2
                || parameterTypes[0] != CliType.String
            )
                return null;
            // Format(string, object[]), or Format(string, object ...) with one to three object arguments.
            bool supported =
                parameterTypes.Length == 2
                    && parameterTypes[1].Kind == TypeKind.Array
                    && parameterTypes[1].Element == CliType.Object
                || parameterTypes.Length is >= 2 and <= 4
                    && parameterTypes.Skip(1).All(parameterType => parameterType == CliType.Object);
            if (!supported)
                return null;
            var type = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
                TypeName(typeHandle) == "NilFramework.CompilerServices.CompositeFormatting"
            );
            if (type.IsNil)
                throw new CompilationException("String.Format requires the framework composite layout profile");
            var methods = metadata
                .GetTypeDefinition(type)
                .GetMethods()
                .Where(methodHandle =>
                {
                    var definition = metadata.GetMethodDefinition(methodHandle);
                    var actual = definition.DecodeSignature(signatures, null);
                    return metadata.GetString(definition.Name) == "Format"
                        && !actual.Header.IsInstance
                        && actual.ReturnType == signature.ReturnType
                        && actual.ParameterTypes.SequenceEqual(parameterTypes);
                })
                .ToArray();
            if (methods.Length != 1)
                throw new CompilationException("Invalid composite layout helper contract");
            return new(Discover(methods[0]).Symbol, parameterTypes, CliType.String, Special: "string_algorithm");
        }
        // Instance methods that may have a helper. Any other member of String is not handled here.
        if (
            name
            is not (
                "StartsWith"
                or "EndsWith"
                or "Contains"
                or "IndexOf"
                or "LastIndexOf"
                or "IndexOfAny"
                or "Replace"
                or "CompareTo"
                or "Split"
                or "Trim"
                or "TrimStart"
                or "TrimEnd"
                or "ToLower"
                or "ToUpper"
                or "ToLowerInvariant"
                or "ToUpperInvariant"
            )
        )
            return null;
        var requested = member.DecodeMethodSignature(signatures, null);
        if (!requested.Header.IsInstance || requested.GenericParameterCount != 0)
            return null;
        // Match the complete closed signature; unsupported overloads keep a diagnostic.
        // The parameter list a helper must have: the receiver string followed by the parameters of the call.
        var arguments = new[] { CliType.String }.Concat(requested.ParameterTypes).ToArray();
        var helper = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.StringAlgorithms"
        );
        if (helper.IsNil)
            throw new CompilationException("String algorithms require the framework string profile");
        var matches = metadata
            .GetTypeDefinition(helper)
            .GetMethods()
            .Where(methodHandle =>
            {
                var definition = metadata.GetMethodDefinition(methodHandle);
                if (metadata.GetString(definition.Name) != name)
                    return false;
                var actual = definition.DecodeSignature(signatures, null);
                return !actual.Header.IsInstance
                    && actual.GenericParameterCount == 0
                    && actual.ReturnType == requested.ReturnType
                    && actual.ParameterTypes.SequenceEqual(arguments);
            })
            .ToArray();
        // No helper for this overload.
        if (matches.Length == 0)
            return null;
        // More than one helper with the same name and signature cannot be told apart.
        if (matches.Length != 1)
            throw new CompilationException("Invalid string algorithm helper contract");
        return new(
            Discover(matches[0]).Symbol,
            arguments,
            requested.ReturnType,
            Receiver: true,
            Special: "string_algorithm"
        );
    }
}
