// Enum operations that identify the enum by a System.Type object instead of a generic argument: Enum.GetNames(Type),
// GetValues(Type), GetUnderlyingType(Type), GetName, IsDefined, Parse and TryParse.
//
// The calls are redirected to the C# helper class NilFramework.CompilerServices.EnumTypeAlgorithms. Framework code
// reaches the per-enum data through stub methods on TypeMetadata (EnumNames, EnumValues, EnumName, EnumParse,
// EnumTryParse, IntegralBits). This file replaces those stubs with generated functions that switch on the run-time
// type id and forward to EnumMetadata`1 instantiated over the matching enum.
//
// ResolveTypeEnumAlgorithm is called from ResolveMethod (Generics.cs), RuntimeEnumMetadataIntrinsic from Intrinsic
// (Sequences.cs), DiscoverRuntimeEnumMetadata from the discovery loop and EmitRuntimeEnumMetadata from the module
// writer (both in AotCompiler.cs).
//
// Exception kinds passed to ha_exception_raise in this file: 6 ArgumentException, 8 ArgumentOutOfRangeException.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Names of the TypeMetadata enum stubs (EnumNames, EnumValues, EnumName, EnumParse, EnumTryParse)
    /// called by reachable code.</summary>
    private readonly HashSet<string> runtimeEnumOperations = [];

    /// <summary>For each enum type that has a run-time type id and each stub in use, the EnumMetadata`1 method that
    /// the generated switch forwards to.</summary>
    private readonly Dictionary<(CliType Type, string Operation), MethodModel> runtimeEnumTargets = [];

    /// <summary>Set when TypeMetadata.IntegralBits is called, so that ha_enum_integral_bits must be
    /// emitted.</summary>
    private bool enumIntegralBits;

    /// <summary>Redirects a call to a non-generic static System.Enum method whose first parameter is a System.Type to
    /// the method with the same name and signature on the EnumTypeAlgorithms helper class.</summary>
    /// <returns>The discovered helper method, or null when the instruction is not such a call.</returns>
    private MethodModel? ResolveTypeEnumAlgorithm(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference)
            return null;
        var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        string name = metadata.GetString(member.Name);
        if (
            metadata.GetString(parent.Namespace) != "System"
            || metadata.GetString(parent.Name) != "Enum"
            || name
                is not (
                    "GetNames"
                    or "GetValues"
                    or "GetUnderlyingType"
                    or "GetName"
                    or "IsDefined"
                    or "Parse"
                    or "TryParse"
                )
        )
            return null;
        // The signature the call site expects. Its first parameter must be System.Type.
        var requested = member.DecodeMethodSignature(signatures, null);
        if (
            requested.Header.IsInstance
            || requested.GenericParameterCount != 0
            || requested.ParameterTypes.Length < 1
            || requested.ParameterTypes[0].Definition.IsNil
            || ProfileTypeName(requested.ParameterTypes[0].Definition) != "System.Type"
        )
            throw new CompilationException("Invalid type-based Enum contract");
        // The helper class, which must be part of the compiled metadata.
        var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.EnumTypeAlgorithms"
        );
        if (owner.IsNil)
            throw new CompilationException("Type-based enum APIs require the bounded framework type profile");
        // Pick the helper overload whose signature equals the requested one.
        foreach (var handle in metadata.GetTypeDefinition(owner).GetMethods())
        {
            var method = metadata.GetMethodDefinition(handle);
            if (metadata.GetString(method.Name) != name)
                continue;
            var signature = method.DecodeSignature(signatures, null);
            if (
                !signature.Header.IsInstance
                && signature.GenericParameterCount == 0
                && signature.ReturnType == requested.ReturnType
                && signature.ParameterTypes.SequenceEqual(requested.ParameterTypes)
            )
                return Discover(handle);
        }
        throw new CompilationException("Invalid type-based Enum helper contract");
    }

    /// <summary>Replaces calls to the TypeMetadata stubs used by the enum helpers. IntegralBits(object) becomes a
    /// call to the generated ha_enum_integral_bits. EnumNames, EnumValues, EnumName, EnumParse and EnumTryParse
    /// become calls to the generated functions ha_type_metadata_&lt;name&gt;, whose first argument is a run-time type
    /// id.</summary>
    /// <returns>The intrinsic, or null when the instruction does not call one of these stubs.</returns>
    private RuntimeIntrinsic? RuntimeEnumMetadataIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MethodDefinition)
            return null;
        var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        if (TypeName(method.GetDeclaringType()) != "NilFramework.CompilerServices.TypeMetadata")
            return null;
        string name = metadata.GetString(method.Name);
        // IntegralBits(object): the 64-bit pattern of a boxed integer or enum value.
        if (name == "IntegralBits")
        {
            var bitsSignature = method.DecodeSignature(signatures, null);
            if (
                bitsSignature.Header.IsInstance
                || bitsSignature.GenericParameterCount != 0
                || bitsSignature.ReturnType != CliType.UInt64
                || !bitsSignature.ParameterTypes.SequenceEqual(new[] { CliType.Object })
            )
                throw new CompilationException("Invalid enum integral object contract");
            enumIntegralBits = true;
            return new(
                "ha_enum_integral_bits",
                [CliType.Object],
                CliType.UInt64,
                Special: "type_metadata_integral_bits"
            );
        }
        if (name is not ("EnumNames" or "EnumValues" or "EnumName" or "EnumParse" or "EnumTryParse"))
            return null;
        // The signature each stub must have. The leading Int32 parameter is the run-time type id of the enum.
        var result = name switch
        {
            "EnumNames" => new CliType(TypeKind.Array, Element: CliType.String),
            "EnumValues" => CliType.ArrayBase,
            "EnumName" => CliType.String,
            _ => CliType.Object,
        };
        var parameters =
            name == "EnumName" ? new[] { CliType.Int32, CliType.UInt64 }
            : name is "EnumParse" or "EnumTryParse" ? new[] { CliType.Int32, CliType.String, CliType.Boolean }
            : new[] { CliType.Int32 };
        var signature = method.DecodeSignature(signatures, null);
        if (
            signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != result
            || !signature.ParameterTypes.SequenceEqual(parameters)
        )
            throw new CompilationException("Invalid bounded enum table contract");
        // Remember the operation so that its forwarding function is discovered and emitted.
        runtimeEnumOperations.Add(name);
        // EnumName and EnumTryParse may return null; for the other operations a null result counts as a failed call.
        return new(
            "ha_type_metadata_" + name,
            parameters,
            result,
            Special: "type_metadata_" + name,
            NullableResult: name is "EnumName" or "EnumTryParse"
        );
    }

    /// <summary>For every enum type that has a run-time type id and every stub in use, discovers the EnumMetadata`1
    /// method that implements the operation for that enum. It runs in the discovery loop, so enums and operations
    /// found later are handled on a following pass.</summary>
    private void DiscoverRuntimeEnumMetadata()
    {
        if (runtimeEnumOperations.Count == 0)
            return;
        var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.EnumMetadata`1"
        );
        if (owner.IsNil)
            throw new CompilationException("Enum metadata helpers are missing");
        foreach (var type in runtimeTypeIds.Keys.Where(candidate => candidate.IsEnum).ToArray())
        foreach (string operation in runtimeEnumOperations.ToArray())
        {
            if (runtimeEnumTargets.ContainsKey((type, operation)))
                continue;
            // The EnumMetadata`1 method that implements the stub.
            string name = operation switch
            {
                "EnumNames" => "GetNames",
                "EnumValues" => "GetValues",
                "EnumName" => "GetNameBits",
                "EnumParse" => "ParseBoxed",
                _ => "TryParseBoxed",
            };
            var handles = metadata
                .GetTypeDefinition(owner)
                .GetMethods()
                .Where(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == name)
                .ToArray();
            if (handles.Length != 1)
                throw new CompilationException("Invalid generic enum table helper contract");
            // The helper is instantiated over the enum. Its signature must be the stub's signature without the type
            // id.
            var context = new GenericContext([type], []);
            var signature = metadata.GetMethodDefinition(handles[0]).DecodeSignature(signatures, context);
            var result = operation switch
            {
                "EnumName" => CliType.String,
                "EnumParse" or "EnumTryParse" => CliType.Object,
                _ => new CliType(TypeKind.Array, Element: operation == "EnumNames" ? CliType.String : type),
            };
            var parameters =
                operation == "EnumName" ? new[] { CliType.UInt64 }
                : operation is "EnumParse" or "EnumTryParse" ? new[] { CliType.String, CliType.Boolean }
                : Array.Empty<CliType>();
            if (
                signature.Header.IsInstance
                || signature.GenericParameterCount != 0
                || !signature.ParameterTypes.SequenceEqual(parameters)
                || signature.ReturnType != result
            )
                throw new CompilationException("Invalid generic enum table helper contract");
            runtimeEnumTargets.Add((type, operation), Discover(handles[0], context: context));
        }
    }

    /// <summary>Writes ha_enum_integral_bits when it is needed and one ha_type_metadata_&lt;operation&gt; function
    /// for each stub in use.</summary>
    private void EmitRuntimeEnumMetadata(StringBuilder output)
    {
        // ha_enum_integral_bits(ctx, object): compares the object with every boxed integer type (enums included,
        // native integers and Boolean excluded) and returns the value widened to 64 bits. Any other object raises
        // ArgumentException (kind 6).
        if (enumIntegralBits)
        {
            output.AppendLine("define private i64 @ha_enum_integral_bits(ptr %ctx,ptr %object) {\nentry:");
            int index = 0;
            foreach (
                var type in boxedValues.Where(boxedType =>
                    boxedType.IsInteger && !boxedType.IsNativeInteger && boxedType.Kind != TypeKind.Boolean
                )
            )
            {
                // The real size and signedness of the integer. Values narrower than 32 bits are held in an i32.
                int width =
                    type.Kind is TypeKind.Byte or TypeKind.SByte ? 8
                    : type.Kind is TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Char ? 16
                    : type.Bits;
                bool signed = type.Kind is TypeKind.SByte or TypeKind.Int16 or TypeKind.Int32 or TypeKind.Int64;
                output.AppendLine(
                    $"  %match{index} = call i32 @ha_object_type_equals(ptr %object,ptr @{BoxSymbol(type)}_info)\n  %ok{index} = icmp ne i32 %match{index},0\n  br i1 %ok{index},label %hit{index},label %next{index}\nhit{index}:\n  %address{index} = getelementptr %{BoxSymbol(type)},ptr %object,i32 0,i32 1\n  %value{index} = load {type.Llvm},ptr %address{index},align 4"
                );
                // Sign- or zero-extend from the real width, so that the result is the 64-bit value of the integer.
                if (width == 64)
                    output.AppendLine($"  ret i64 %value{index}");
                else
                {
                    string value = $"%value{index}";
                    if (width < 32)
                    {
                        output.AppendLine($"  %small{index} = trunc i32 {value} to i{width}");
                        value = $"%small{index}";
                    }
                    output.AppendLine(
                        $"  %bits{index} = {(signed ? "sext" : "zext")} i{width} {value} to i64\n  ret i64 %bits{index}"
                    );
                }
                output.AppendLine($"next{index}:");
                index++;
            }
            output.AppendLine("  call void @ha_exception_raise(ptr %ctx,i32 6)\n  ret i64 0\n}");
        }
        // One function per stub: switch on the type id and call the helper discovered for that enum, passing the
        // remaining arguments through. An id that does not belong to a known enum raises ArgumentOutOfRangeException
        // (kind 8).
        foreach (string operation in runtimeEnumOperations)
        {
            // The parameters after the type id. The same text serves as the parameter list of the definition and
            // as the argument list of the forwarded call.
            string extra =
                operation == "EnumName" ? ",i64 %bits"
                : operation is "EnumParse" or "EnumTryParse" ? ",ptr %value,i32 %ignoreCase"
                : "";
            output.AppendLine(
                $"define private ptr @ha_type_metadata_{operation}(ptr %ctx,i32 %id{extra}) {{\nentry:\n  switch i32 %id,label %invalid ["
            );
            foreach (var item in runtimeEnumTargets.Where(entry => entry.Key.Operation == operation))
                output.AppendLine(
                    $"    i32 {runtimeTypeIds[item.Key.Type]},label %item{runtimeTypeIds[item.Key.Type]}"
                );
            output.AppendLine("  ]");
            foreach (var item in runtimeEnumTargets.Where(entry => entry.Key.Operation == operation))
            {
                int id = runtimeTypeIds[item.Key.Type];
                output.AppendLine(
                    $"item{id}:\n  %result{id} = call ptr @{item.Value.Symbol}(ptr %ctx{extra})\n  ret ptr %result{id}"
                );
            }
            output.AppendLine("invalid:\n  call void @ha_exception_raise(ptr %ctx,i32 8)\n  ret ptr null\n}");
        }
    }
}
