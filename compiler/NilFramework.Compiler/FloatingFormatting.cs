// Text conversion for float and double: ToString() and ToString(string) on System.Single and System.Double, and
// Single.Parse, Double.Parse and the TryParse counterparts.
//
// The work is done by C# code in the framework class NilFramework.CompilerServices.FloatingFormat. This file finds
// those helper methods, redirects call sites to them and lowers the helper's DoubleBits and SingleBits methods to an
// LLVM bitcast.
//
// FloatingIntrinsic is called from Intrinsic (Sequences.cs) and ResolveFloatingFormat from ResolveMethod
// (Generics.cs). FloatingFormatter and FloatingString are also used by the object ToString code in EnumFormatting.cs
// and ConstrainedObjects.cs.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>The discovered FormatSingle and FormatDouble helpers, keyed by the Single or Double type.</summary>
    private readonly Dictionary<CliType, MethodModel> floatingFormatters = [];

    /// <summary>Returns the FloatingFormat helper that formats a value of the given type, discovering it on first
    /// use. The helper must be the only method named FormatSingle or FormatDouble and must have the shape static
    /// string F(value, string format).</summary>
    /// <param name="type">CliType.Single or CliType.Double.</param>
    private MethodModel FloatingFormatter(CliType type)
    {
        if (floatingFormatters.TryGetValue(type, out var known))
            return known;
        var helper = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.FloatingFormat"
        );
        if (helper.IsNil)
            throw new CompilationException("Floating point text requires the framework formatting profile");
        string name = type == CliType.Single ? "FormatSingle" : "FormatDouble";
        var candidates = metadata
            .GetTypeDefinition(helper)
            .GetMethods()
            .Where(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == name)
            .ToArray();
        if (candidates.Length != 1)
            throw new CompilationException("Invalid floating point formatter contract: one exact entry is required");
        var handle = candidates[0];
        var definition = metadata.GetMethodDefinition(handle);
        var signature = definition.DecodeSignature(signatures, null);
        if (
            (definition.Attributes & MethodAttributes.Static) == 0
            || signature.GenericParameterCount != 0
            || signature.ReturnType != CliType.String
            || !signature.ParameterTypes.SequenceEqual(new[] { type, CliType.String })
        )
            throw new CompilationException("Invalid floating point formatter contract");
        var method = Discover(handle);
        floatingFormatters.Add(type, method);
        return method;
    }

    /// <summary>Builds the intrinsic for ToString on a float or double that is addressed by reference. The
    /// "scalar_string" lowering loads the value from the address and calls the helper with the format string, or with
    /// null when the call has none.</summary>
    /// <param name="type">CliType.Single or CliType.Double.</param>
    /// <param name="formatArgument">True when the call site passes a format string.</param>
    private RuntimeIntrinsic FloatingString(CliType type, bool formatArgument = false) =>
        new(
            FloatingFormatter(type).Symbol,
            new[] { new CliType(TypeKind.ByRef, Element: type, ReadOnly: true) }
                .Concat(formatArgument ? new[] { CliType.String } : [])
                .ToArray(),
            CliType.String,
            Receiver: true,
            Special: "scalar_string"
        );

    /// <summary>Recognises calls to FloatingFormat.DoubleBits and SingleBits and to ToString() and ToString(string)
    /// on System.Single and System.Double. Returns null for any other instruction.</summary>
    private RuntimeIntrinsic? FloatingIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // A call to a method definition: only DoubleBits and SingleBits of FloatingFormat are intrinsics. They become
        // a bitcast from the floating-point value to the unsigned integer of the same width.
        if (token.Kind == HandleKind.MethodDefinition)
        {
            var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            if (TypeName(method.GetDeclaringType()) != "NilFramework.CompilerServices.FloatingFormat")
                return null;
            string name = metadata.GetString(method.Name);
            if (name is not ("DoubleBits" or "SingleBits"))
                return null;
            var signature = method.DecodeSignature(signatures, null);
            var type = name == "DoubleBits" ? CliType.Double : CliType.Single;
            var result = name == "DoubleBits" ? CliType.UInt64 : CliType.UInt32;
            if (
                signature.Header.IsInstance
                || signature.GenericParameterCount != 0
                || signature.ReturnType != result
                || !signature.ParameterTypes.SequenceEqual(new[] { type })
            )
                throw new CompilationException("Invalid floating point bit accessor contract");
            return new("", [type], result, Special: "numeric_bitcast");
        }
        // Otherwise look for ToString on System.Single or System.Double with no parameter or with one string
        // parameter.
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference || metadata.GetString(member.Name) != "ToString")
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        string ownerName = metadata.GetString(owner.Name);
        if (metadata.GetString(owner.Namespace) != "System" || ownerName is not ("Double" or "Single"))
            return null;
        var requested = member.DecodeMethodSignature(signatures, null);
        if (
            !requested.Header.IsInstance
            || requested.ReturnType != CliType.String
            || requested.ParameterTypes.Length > 1
            || requested.ParameterTypes.Any(parameterType => parameterType != CliType.String)
        )
            return null;
        return FloatingString(
            ownerName == "Double" ? CliType.Double : CliType.Single,
            requested.ParameterTypes.Length == 1
        );
    }

    /// <summary>Redirects two kinds of call to FloatingFormat helpers: Parse(string) and TryParse(string, out value)
    /// on System.Single and System.Double, and EnumFormatting`1.FormatValue when the type argument is float or
    /// double.</summary>
    /// <param name="instruction">The call instruction.</param>
    /// <param name="caller">The calling method, whose generic context closes the owner type of the call.</param>
    /// <returns>The discovered helper method, or null when the instruction is neither kind of call.</returns>
    private MethodModel? ResolveFloatingFormat(Instruction instruction, MethodModel caller)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        // Parse and TryParse on System.Single or System.Double.
        if (member.Parent.Kind == HandleKind.TypeReference && metadata.GetString(member.Name) is "Parse" or "TryParse")
        {
            var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            string name = metadata.GetString(parent.Name);
            if (metadata.GetString(parent.Namespace) == "System" && name is "Double" or "Single")
            {
                var requested = member.DecodeMethodSignature(signatures, null);
                var type = name == "Double" ? CliType.Double : CliType.Single;
                // The one overload of each method that is redirected; other overloads return null here.
                bool isTryParse = metadata.GetString(member.Name) == "TryParse";
                var parameters = isTryParse
                    ? new[] { CliType.String, new CliType(TypeKind.ByRef, Element: type) }
                    : new[] { CliType.String };
                if (
                    requested.Header.IsInstance
                    || requested.ReturnType != (isTryParse ? CliType.Boolean : type)
                    || !requested.ParameterTypes.SequenceEqual(parameters)
                )
                    return null;
                var helper = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
                    TypeName(typeHandle) == "NilFramework.CompilerServices.FloatingFormat"
                );
                if (helper.IsNil)
                    throw new CompilationException("Floating point parsing requires the framework numeric profile");
                // Name of the helper, one of ParseDouble, ParseSingle, TryParseDouble and TryParseSingle. It must exist
                // exactly once with the requested signature.
                string target = (isTryParse ? "TryParse" : "Parse") + name;
                var methods = metadata
                    .GetTypeDefinition(helper)
                    .GetMethods()
                    .Where(methodHandle =>
                        metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == target
                    )
                    .ToArray();
                if (methods.Length != 1)
                    throw new CompilationException("Invalid floating point parser contract");
                var definition = metadata.GetMethodDefinition(methods[0]);
                var parserSignature = definition.DecodeSignature(signatures, null);
                if (
                    parserSignature.Header.IsInstance
                    || parserSignature.GenericParameterCount != 0
                    || parserSignature.ReturnType != requested.ReturnType
                    || !parserSignature.ParameterTypes.SequenceEqual(parameters)
                )
                    throw new CompilationException("Invalid floating point parser contract");
                return Discover(methods[0]);
            }
        }
        // EnumFormatting`1.FormatValue(value, format) is called by generic code to format a value of a type
        // parameter. When the type argument is float or double the call goes to the floating-point formatter.
        if (member.Parent.Kind != HandleKind.TypeSpecification || metadata.GetString(member.Name) != "FormatValue")
            return null;
        var owner = ResolveOwner(member.Parent, caller.Generic);
        if (
            owner.Definition.IsNil
            || TypeName(owner.Definition) != "NilFramework.CompilerServices.EnumFormatting`1"
            || owner.GenericArguments is not { Length: 1 } typeArguments
            || !typeArguments[0].IsFloat
        )
            return null;
        var signature = member.DecodeMethodSignature(signatures, new GenericContext(typeArguments, []));
        if (
            signature.Header.IsInstance
            || signature.ReturnType != CliType.String
            || !signature.ParameterTypes.SequenceEqual(new[] { typeArguments[0], CliType.String })
        )
            throw new CompilationException("Invalid floating point generic format contract");
        return FloatingFormatter(typeArguments[0]);
    }
}
