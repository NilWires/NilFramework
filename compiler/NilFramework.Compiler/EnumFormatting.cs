// Text for enums and for objects whose type is only known at run time.
//
// This part of AotCompiler handles Enum.ToString and Object.ToString call sites, the accessor stubs of the framework
// helper classes NilFramework.CompilerServices.EnumFormatting`1 and EnumMetadata`1 (Count, Name, Value, Bits and so
// on), and CompositeFormatting.FormatValue. For each enum type that needs text it reads the names and values from
// metadata and emits per-enum lookup functions (ha_enum_name_N and ha_enum_value_N). For ToString on an object
// reference it emits one dispatcher, ha_enum_object_string, that compares the run-time type of the object with every
// type the program can create.
//
// Intrinsic (Sequences.cs) calls EnumTextIntrinsic for each call instruction, the dispatch discovery loop
// (TypeSystem.cs) calls DiscoverEnumStrings, and the module writer (AotCompiler.cs) calls EmitEnumStrings.
//
// Exception kinds passed to ha_exception_raise in this file: 8 ArgumentOutOfRangeException, 13 NotSupportedException.
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>What the compiler knows about one enum type for the purpose of producing text.</summary>
    /// <param name="Type">The enum type.</param>
    /// <param name="Formatter">The discovered instantiation of EnumFormatting`1.Format(ulong, string) for this enum,
    /// or null while only the metadata accessors have been requested.</param>
    /// <param name="Names">The enum's constant fields as (value, name) pairs in ascending unsigned value order. Value
    /// holds the bytes of the constant zero-extended to 64 bits.</param>
    /// <param name="Width">Size of the underlying integer type in bits: 8, 16, 32 or 64.</param>
    /// <param name="Signed">True when the underlying type is a signed integer.</param>
    /// <param name="Flags">True when the enum carries System.FlagsAttribute.</param>
    private sealed record EnumText(
        CliType Type,
        MethodModel? Formatter,
        (ulong Value, string Name)[] Names,
        int Width,
        bool Signed,
        bool Flags
    );

    /// <summary>The enum types whose metadata has been read.</summary>
    private readonly Dictionary<CliType, EnumText> enumText = [];

    /// <summary>Set when some call site needs ha_enum_object_string, the generated ToString dispatcher for object
    /// references.</summary>
    private bool enumObjectString;

    /// <summary>Set when CompositeFormatting.FormatValue is reachable, that is when an object can be formatted with a
    /// format string. CompositeFormatting.Format calls it for an item that has a format specifier.</summary>
    private bool compositeObjectFormats;

    /// <summary>For each boxed integer type, the IntegerFormat helper that ha_enum_object_string calls when it is
    /// given a format string.</summary>
    private readonly Dictionary<CliType, MethodModel> objectIntegerFormatters = [];

    /// <summary>For each concrete reference type, box or array seen by DiscoverEnumStrings, the ToString override
    /// that ha_enum_object_string calls, or null when the type has none.</summary>
    private readonly Dictionary<CliType, MethodModel?> stringOverrides = [];

    /// <summary>The display name of each array type and metadata-defined type in stringOverrides.
    /// ha_enum_object_string returns it for types that have no ToString override.</summary>
    private readonly Dictionary<CliType, string> defaultTypeNames = [];

    /// <summary>Builds the display name of a type, which is what the default Object.ToString returns: namespace and
    /// name, "+" between a declaring type and a nested type, "[]" after an array's element type and "[A,B]" for
    /// generic arguments. A boxed type is named after the type in the box.</summary>
    private string DisplayTypeName(CliType type)
    {
        if (type.Kind == TypeKind.Boxed)
            return DisplayTypeName(type.Element!);
        if (type.Kind == TypeKind.Array)
            return DisplayTypeName(type.Element!) + "[]";
        // An enum is named through its type definition: a copy of the type with Definition set makes the branch below
        // produce the name.
        if (type.IsEnum)
            return DisplayTypeName(
                DefinedType(type.EnumDefinition) with
                {
                    Definition = type.EnumDefinition,
                    Token = 0,
                    Kind = TypeKind.Reference,
                }
            );
        // A type defined in metadata.
        if (!type.Definition.IsNil)
        {
            // Full name of a type definition. A nested type is prefixed with the name of its declaring type and "+".
            string Name(TypeDefinitionHandle handle)
            {
                var definition = metadata.GetTypeDefinition(handle);
                var parent = definition.GetDeclaringType();
                return parent.IsNil
                    ? (
                        metadata.GetString(definition.Namespace) is { Length: > 0 } namespaceName
                            ? namespaceName + "."
                            : ""
                    ) + metadata.GetString(definition.Name)
                    : Name(parent) + "+" + metadata.GetString(definition.Name);
            }
            return Name(type.Definition)
                + (
                    type.GenericArguments is { Length: > 0 } genericArguments
                        ? "[" + string.Join(",", genericArguments.Select(DisplayTypeName)) + "]"
                        : ""
                );
        }
        // Types without a definition: the built-in base types and primitives, named after their TypeKind.
        if (type == CliType.ValueTypeBase)
            return "System.ValueType";
        if (type.IsNativeInteger)
            return type.Kind == TypeKind.NativeInt ? "System.IntPtr" : "System.UIntPtr";
        return "System." + (type == CliType.Object ? "Object" : type.Kind.ToString());
    }

    /// <summary>Returns the EnumText of an enum type, reading the enum's fields and attributes from metadata on first
    /// use.</summary>
    /// <param name="type">An enum type.</param>
    /// <param name="formatting">When true, the EnumFormatting`1.Format helper for this enum is also discovered, so
    /// that Formatter is set in the result. Pass false when only names and values are needed.</param>
    private EnumText RememberEnumText(CliType type, bool formatting = true)
    {
        if (enumText.TryGetValue(type, out var known))
            return formatting && known.Formatter == null ? DiscoverEnumFormatter(known) : known;
        // CliType.Bits reports 32 for the 8- and 16-bit integer kinds, so the real width of the underlying type is
        // derived from the kind.
        int width =
            type.Kind is TypeKind.Byte or TypeKind.SByte ? 8
            : type.Kind is TypeKind.Int16 or TypeKind.UInt16 ? 16
            : type.Bits;
        bool signed = type.Kind is TypeKind.SByte or TypeKind.Int16 or TypeKind.Int32 or TypeKind.Int64;
        var definition = metadata.GetTypeDefinition(type.EnumDefinition);
        var names = new List<(ulong Value, string Name)>();
        // Collect every field that has a constant value. Those are the enum members.
        foreach (var fieldHandle in definition.GetFields())
        {
            var field = metadata.GetFieldDefinition(fieldHandle);
            var constant = field.GetDefaultValue();
            if (constant.IsNil)
                continue;
            // The constant blob holds the value in little-endian order, in the size of the underlying type.
            var constantRow = metadata.GetConstant(constant);
            var bytes = metadata.GetBlobBytes(constantRow.Value);
            ulong bits = 0;
            for (int i = 0; i < bytes.Length; i++)
                bits |= (ulong)bytes[i] << (i * 8);
            string name = metadata.GetString(field.Name);
            // The name is registered as a string literal of the module; ha_enum_name_N returns it.
            RememberLiteral(name);
            names.Add((bits, name));
        }
        // The enum is a flags enum when one of its custom attributes is constructed through a member reference to
        // System.FlagsAttribute.
        bool flags = definition
            .GetCustomAttributes()
            .Select(metadata.GetCustomAttribute)
            .Any(attribute =>
            {
                if (attribute.Constructor.Kind != HandleKind.MemberReference)
                    return false;
                var constructor = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                if (constructor.Parent.Kind != HandleKind.TypeReference)
                    return false;
                var attributeType = metadata.GetTypeReference((TypeReferenceHandle)constructor.Parent);
                return metadata.GetString(attributeType.Namespace) == "System"
                    && metadata.GetString(attributeType.Name) == "FlagsAttribute";
            });
        // Publish metadata before discovery: Format calls the metadata intrinsics.
        // Order the table by unsigned value unless it is already ascending.
        var values = names.Select(pair => pair.Value).ToArray();
        var labels = names.Select(pair => pair.Name).ToArray();
        if (values.Zip(values.Skip(1), (left, right) => left > right).Any(descending => descending))
            Array.Sort(values, labels);
        // The record is stored without a formatter first, for the reason given above.
        var record = new EnumText(
            type,
            null!,
            values.Zip(labels, (value, name) => (value, name)).ToArray(),
            width,
            signed,
            flags
        );
        enumText.Add(type, record);
        return formatting ? DiscoverEnumFormatter(record) : record;
    }

    /// <summary>Discovers EnumFormatting`1.Format instantiated over the record's enum type and stores it as the
    /// record's Formatter.</summary>
    /// <returns>The updated record, which also replaces the entry in enumText.</returns>
    private EnumText DiscoverEnumFormatter(EnumText record)
    {
        var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.EnumFormatting`1"
        );
        if (owner.IsNil)
            throw new CompilationException("Enum formatting requires the NilFramework collections profile");
        var method = metadata
            .GetTypeDefinition(owner)
            .GetMethods()
            .Single(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Format");
        var formatter = Discover(method, context: new GenericContext([record.Type], []));
        record = record with { Formatter = formatter };
        enumText[record.Type] = record;
        return record;
    }

    /// <summary>Recognises the call sites this file replaces and returns the intrinsic that describes the
    /// replacement, or null when the instruction is something else. The cases, in order:
    /// CompositeFormatting.FormatValue; the metadata accessors of EnumFormatting`1 and EnumMetadata`1 inside code
    /// instantiated over an enum; Object members called on a Nullable through a constrained prefix; ToString on a
    /// struct, on an enum value and on an object reference.</summary>
    /// <param name="instruction">A call instruction whose operand is a method token.</param>
    private RuntimeIntrinsic? EnumTextIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // Case 1: CompositeFormatting.FormatValue(object, string). Its C# body only throws; the call is redirected to
        // the generated dispatcher ha_enum_object_string with the format string as the second argument.
        if (token.Kind == HandleKind.MethodDefinition)
        {
            var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            if (
                TypeName(method.GetDeclaringType()) == "NilFramework.CompilerServices.CompositeFormatting"
                && metadata.GetString(method.Name) == "FormatValue"
            )
            {
                var formatSignature = method.DecodeSignature(signatures, null);
                if (
                    formatSignature.Header.IsInstance
                    || formatSignature.GenericParameterCount != 0
                    || formatSignature.ReturnType != CliType.String
                    || !formatSignature.ParameterTypes.SequenceEqual(new[] { CliType.Object, CliType.String })
                )
                    throw new CompilationException("Invalid composite object formatter contract");
                // Both flags make DiscoverEnumStrings and EmitEnumStrings produce the dispatcher, including the
                // integer formatters needed for a format string.
                enumObjectString = true;
                compositeObjectFormats = true;
                // NullableResult: a null result is passed on to the caller and is not treated as a failed call.
                return new(
                    "ha_enum_object_string",
                    [CliType.Object, CliType.String],
                    CliType.String,
                    Special: "enum_object_string",
                    NullableResult: true
                );
            }
        }
        // Case 2: the method being compiled belongs to a type instantiated over exactly one enum type. Calls to the
        // accessor stubs of EnumFormatting`1 or EnumMetadata`1 are answered from the enum's metadata.
        if (activeMethod?.Generic.Types is { Length: 1 } types && types[0].IsEnum)
        {
            // Name of the called method when it is declared on one of the two helper classes, otherwise null.
            string? accessor = null;
            // The call names the method definition directly.
            if (token.Kind == HandleKind.MethodDefinition)
            {
                var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
                if (
                    TypeName(method.GetDeclaringType())
                    is "NilFramework.CompilerServices.EnumFormatting`1"
                        or "NilFramework.CompilerServices.EnumMetadata`1"
                )
                    accessor = metadata.GetString(method.Name);
            }
            // The call goes through a member reference on a generic instantiation. The instantiation must be over the
            // same enum as the method being compiled.
            else if (token.Kind == HandleKind.MemberReference)
            {
                var memberReference = metadata.GetMemberReference((MemberReferenceHandle)token);
                if (
                    memberReference.Parent.Kind == HandleKind.TypeSpecification
                    && ResolveOwner(memberReference.Parent, activeMethod.Generic) is { Definition.IsNil: false } owner
                    && TypeName(owner.Definition)
                        is "NilFramework.CompilerServices.EnumFormatting`1"
                            or "NilFramework.CompilerServices.EnumMetadata`1"
                )
                {
                    accessor = metadata.GetString(memberReference.Name);
                    if (owner.GenericArguments is not { } arguments || !arguments.SequenceEqual(types))
                        throw new CompilationException("Enum metadata intrinsic owning type mismatch");
                }
            }
            // Only these accessors are intrinsics. Other methods of the helper classes are compiled as ordinary code.
            if (
                accessor
                is "Bits"
                    or "FromBits"
                    or "Name"
                    or "Value"
                    or "Count"
                    or "Width"
                    or "Signed"
                    or "Flags"
                    or "Fold"
            )
            {
                // Check that the accessor has the signature the replacement assumes.
                var accessorSignature =
                    token.Kind == HandleKind.MethodDefinition
                        ? metadata
                            .GetMethodDefinition((MethodDefinitionHandle)token)
                            .DecodeSignature(signatures, activeMethod.Generic)
                        : metadata
                            .GetMemberReference((MemberReferenceHandle)token)
                            .DecodeMethodSignature(signatures, activeMethod.Generic);
                // The signature each accessor must have.
                CliType result = accessor switch
                {
                    "Bits" or "Value" => CliType.UInt64,
                    "FromBits" => types[0],
                    "Name" => CliType.String,
                    "Signed" or "Flags" => CliType.Boolean,
                    _ => CliType.Int32,
                };
                CliType[] parameters = accessor switch
                {
                    "Bits" => [types[0]],
                    "FromBits" => [CliType.UInt64],
                    "Name" or "Value" or "Fold" => [CliType.Int32],
                    _ => [],
                };
                if (
                    accessorSignature.Header.IsInstance
                    || accessorSignature.GenericParameterCount != 0
                    || accessorSignature.ReturnType != result
                    || !accessorSignature.ParameterTypes.SequenceEqual(parameters)
                )
                    throw new CompilationException("Invalid enum metadata intrinsic signature: " + accessor);
                // Only names and values are needed here, not the formatter.
                var info = RememberEnumText(types[0], formatting: false);
                string name = accessor;
                // Fold(scalar): case folding of one Unicode scalar, limited to the characters that occur in this
                // enum's names (see EnumUnicode.cs).
                if (name == "Fold")
                {
                    RememberEnumFold(info);
                    return new(
                        "ha_enum_fold_" + MetadataTokens.GetRowNumber(types[0].EnumDefinition),
                        [CliType.Int32],
                        CliType.Int32
                    );
                }
                // Bits(value) and FromBits(bits) convert between the enum value and its 64-bit pattern with inline
                // instructions; no function is called.
                if (name == "Bits")
                    return new("", [types[0]], CliType.UInt64, Special: "enum_bits");
                if (name == "FromBits")
                    return new("", [CliType.UInt64], types[0], Special: "enum_from_bits");
                // Name(index) and Value(index) call the per-enum lookup functions written by EmitEnumStrings. The
                // number in the symbol is the row number of the enum's type definition.
                if (name == "Name")
                    return new(
                        "ha_enum_name_" + MetadataTokens.GetRowNumber(types[0].EnumDefinition),
                        [CliType.Int32],
                        CliType.String
                    );
                if (name == "Value")
                    return new(
                        "ha_enum_value_" + MetadataTokens.GetRowNumber(types[0].EnumDefinition),
                        [CliType.Int32],
                        CliType.UInt64,
                        Special: "enum_metadata"
                    );
                // Count, Width, Signed and Flags are compile-time constants. The "enum_constant" lowering takes the
                // constant from the ExceptionKind field of the intrinsic.
                int? value = name switch
                {
                    "Count" => info.Names.Length,
                    "Width" => info.Width,
                    "Signed" => info.Signed ? 1 : 0,
                    "Flags" => info.Flags ? 1 : 0,
                    _ => null,
                };
                if (value != null)
                    return new(
                        "",
                        [],
                        name is "Signed" or "Flags" ? CliType.Boolean : CliType.Int32,
                        Special: "enum_constant",
                        ExceptionKind: value.Value
                    );
            }
        }
        // The remaining cases are calls through a member reference whose parent is a type reference, that is a member
        // of a base-library type.
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference)
            return null;
        var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        // A non-virtual call to a System.Object member is not handled here.
        if (
            metadata.GetString(parent.Namespace) == "System"
            && metadata.GetString(parent.Name) == "Object"
            && instruction.Op == OpCodes.Call
        )
            return null;
        // The instruction immediately before this one. A constrained prefix there names the static type of the
        // receiver, which is passed by address.
        var preceding = activeMethod?.Instructions.LastOrDefault(candidate => candidate.Next == instruction.Offset);
        // Case 3: constrained callvirt of Object.ToString, GetHashCode or Equals on a Nullable value. The call goes
        // to the method of that name declared on the Nullable type itself.
        if (
            metadata.GetString(parent.Namespace) == "System"
            && metadata.GetString(parent.Name) == "Object"
            && preceding?.Op == OpCodes.Constrained
            && NullableElement(TokenType(preceding)) != null
        )
        {
            var nullableType = TokenType(preceding);
            string methodName = metadata.GetString(member.Name);
            if (methodName is "ToString" or "GetHashCode" or "Equals")
            {
                ValidateConstrainedIntrinsic(instruction);
                var handle = metadata
                    .GetTypeDefinition(nullableType.Definition)
                    .GetMethods()
                    .Single(methodHandle =>
                        metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == methodName
                    );
                var implementation = Discover(handle, context: TypeContext(nullableType));
                return new(
                    implementation.Symbol,
                    implementation.Arguments,
                    implementation.Signature.ReturnType,
                    Receiver: true,
                    Special: "nullable_instance"
                );
            }
        }
        // From here on only ToString is handled.
        if (metadata.GetString(member.Name) != "ToString")
            return null;
        // Case 4: constrained callvirt of Object.ToString on a struct. The override is found through the binding
        // resolver or, when no resolver is configured, by scanning metadata. When the struct has no override,
        // execution continues with the cases below.
        if (
            metadata.GetString(parent.Namespace) == "System"
            && metadata.GetString(parent.Name) == "Object"
            && preceding?.Op == OpCodes.Constrained
            && TokenType(preceding) is { Kind: TypeKind.ValueType } valueType
            && !valueType.Definition.IsNil
        )
        {
            var request = new DispatchBindingRequest(ExportBindingType(valueType), null, "System.Object.ToString");
            var resolved =
                bindingResolver == null
                    ? null
                    : ResolverCall("constrained ToString " + valueType, () => bindingResolver.ResolveDispatch(request));
            // The result of the metadata scan; used only without a binding resolver.
            var legacy = bindingResolver == null ? LegacyStringOverride(valueType) : null;
            if (legacy != null)
            {
                ValidateConstrainedIntrinsic(instruction);
                return new(
                    legacy.Symbol,
                    legacy.Arguments,
                    legacy.Signature.ReturnType,
                    Receiver: true,
                    Special: "nullable_instance",
                    NullableResult: true
                );
            }
            if (resolved != null)
            {
                ValidateConstrainedIntrinsic(instruction);
                var implementation = DiscoverBinding(NormalizeBinding(resolved));
                return new(
                    implementation.Symbol,
                    implementation.Arguments,
                    implementation.Signature.ReturnType,
                    Receiver: true,
                    Special: "nullable_instance",
                    NullableResult: true
                );
            }
        }
        // What is left must be ToString() or ToString(string) declared on System.Object or System.Enum.
        if (
            metadata.GetString(parent.Namespace) != "System"
            || metadata.GetString(parent.Name) is not ("Object" or "Enum")
        )
            return null;
        var signature = member.DecodeMethodSignature(signatures, null);
        if (
            !signature.Header.IsInstance
            || signature.ReturnType != CliType.String
            || signature.ParameterTypes.Length > 1
            || signature.ParameterTypes.Any(parameterType => parameterType != CliType.String)
        )
            return null;
        // Case 5: the receiver is an enum value addressed through a constrained prefix. The enum's formatter is
        // called directly. The "enum_string" lowering loads the value, widens it to 64 bits and passes a null format
        // when the call has none.
        if (preceding?.Op == OpCodes.Constrained && TokenType(preceding) is { IsEnum: true } type)
        {
            ValidateConstrainedIntrinsic(instruction);
            var info = RememberEnumText(type);
            return new(
                info.Formatter!.Symbol,
                new[] { new CliType(TypeKind.ByRef, Element: type, ReadOnly: true) }
                    .Concat(signature.ParameterTypes)
                    .ToArray(),
                CliType.String,
                Receiver: true,
                Special: "enum_string"
            );
        }
        // Case 6: the receiver is an object reference. The generated dispatcher finds the type at run time.
        enumObjectString = true;
        return new(
            "ha_enum_object_string",
            new[] { CliType.Object }.Concat(signature.ParameterTypes).ToArray(),
            CliType.String,
            Receiver: true,
            Special: "enum_object_string",
            NullableResult: true
        );
    }

    /// <summary>Rejects a constrained call replaced by an intrinsic when the callvirt is a branch target or lies on
    /// the boundary of a try, handler or filter region. The prefix and the call are lowered as one unit, so control
    /// must not enter between them.</summary>
    /// <param name="call">The callvirt instruction that follows the constrained prefix.</param>
    private void ValidateConstrainedIntrinsic(Instruction call)
    {
        var caller = activeMethod!;
        if (
            caller.Instructions.Any(instruction => instruction.BranchTargets.Contains(call.Offset))
            || caller.Regions.Any(region =>
                region.TryOffset == call.Offset
                || region.TryOffset + region.TryLength == call.Offset
                || region.HandlerOffset == call.Offset
                || region.HandlerOffset + region.HandlerLength == call.Offset
                || region.Kind == ExceptionRegionKind.Filter && region.FilterOffset == call.Offset
            )
        )
            throw new CompilationException(
                $"{caller.Name}: control flow or exception boundary cannot split constrained prefix and callvirt at IL_{call.Offset:x4}"
            );
    }

    /// <summary>Discovers everything ha_enum_object_string will call: the formatters of all boxed floating-point,
    /// integer and enum types and the ToString overrides of all concrete reference types. It runs inside the dispatch
    /// discovery loop (TypeSystem.cs), which repeats until no further types or methods appear. It does nothing when
    /// no call site needs the dispatcher.</summary>
    private void DiscoverEnumStrings()
    {
        if (!enumObjectString)
            return;
        // Boxed float and double values are formatted by the FloatingFormat helpers.
        foreach (var type in boxedValues.Where(boxedType => boxedType.IsFloat).ToArray())
            FloatingFormatter(type);
        // When format strings are in use, boxed integers need their IntegerFormat helpers. Boolean, Char and enums
        // are excluded here.
        if (compositeObjectFormats)
            foreach (
                var type in boxedValues
                    .Where(boxedType =>
                        boxedType.IsInteger
                        && !boxedType.IsEnum
                        && boxedType.Kind is not (TypeKind.Boolean or TypeKind.Char)
                    )
                    .ToArray()
            )
            {
                if (objectIntegerFormatters.ContainsKey(type))
                    continue;
                // IntPtr and UIntPtr are formatted as the fixed-width integer of the same size and signedness.
                var scalar = type.IsNativeInteger
                    ? (
                        type.Kind == TypeKind.NativeInt
                            ? (type.Bits == 64 ? CliType.Int64 : CliType.Int32)
                            : (type.Bits == 64 ? CliType.UInt64 : CliType.UInt32)
                    )
                    : type;
                objectIntegerFormatters.Add(type, IntegerFormatter(scalar));
            }
        // Every boxed enum needs its table and its formatter.
        foreach (var type in boxedValues.Where(boxedType => boxedType.IsEnum).ToArray())
            RememberEnumText(type);
        // Literals the dispatcher returns for Boolean values and for a plain System.Object.
        RememberLiteral("True");
        RememberLiteral("False");
        RememberLiteral("System.Object");
        // The framework's exception text formatter, when the assembly contains one, is used for exception objects.
        FindExceptionTextFormatter();
        // Record once, for each concrete reference type (class, box or array), its ToString override and its default
        // name.
        foreach (var actual in ReferenceCandidates().ToArray())
        {
            if (stringOverrides.ContainsKey(actual))
                continue;
            stringOverrides.Add(actual, null);
            // For a box the value type inside it, otherwise the type itself.
            var type = actual.Kind == TypeKind.Boxed ? actual.Element! : actual;
            // Arrays and metadata-defined types other than enums have a display name. Its literal is registered so
            // that the dispatcher can return it.
            if (!type.IsEnum && (type.Kind == TypeKind.Array || !type.Definition.IsNil))
            {
                string text = DisplayTypeName(type);
                RememberLiteral(text);
                defaultTypeNames[actual] = text;
            }
            // Enums and types without a metadata definition (primitives and arrays) have no methods to search.
            if (type.IsEnum || type.Definition.IsNil)
                continue;
            // Without a binding resolver the override is found by scanning metadata.
            if (bindingResolver == null)
            {
                stringOverrides[actual] = LegacyStringOverride(type);
                continue;
            }
            // With a resolver, ask it which method implements Object.ToString for this type.
            var request = new DispatchBindingRequest(ExportBindingType(type), null, "System.Object.ToString");
            var result = ResolverCall("object ToString " + type, () => bindingResolver!.ResolveDispatch(request));
            if (result != null)
                stringOverrides[actual] = DiscoverBinding(NormalizeBinding(result));
        }
    }

    /// <summary>Searches a type and then its base types for an override of ToString(): a virtual, non-static method
    /// without the NewSlot flag that takes no parameters and returns string.</summary>
    /// <returns>The discovered method from the most derived type that declares one, or null.</returns>
    private MethodModel? LegacyStringOverride(CliType type)
    {
        for (var current = type; current != null && !current.Definition.IsNil; current = Parent(current))
            foreach (var handle in metadata.GetTypeDefinition(current.Definition).GetMethods())
            {
                var method = metadata.GetMethodDefinition(handle);
                if (
                    metadata.GetString(method.Name) != "ToString"
                    || (
                        method.Attributes
                        & (
                            System.Reflection.MethodAttributes.Static
                            | System.Reflection.MethodAttributes.Virtual
                            | System.Reflection.MethodAttributes.NewSlot
                        )
                    ) != System.Reflection.MethodAttributes.Virtual
                )
                    continue;
                var signature = method.DecodeSignature(signatures, TypeContext(current));
                if (signature.ReturnType == CliType.String && signature.ParameterTypes.Length == 0)
                    return Discover(handle, context: TypeContext(current));
            }
        return null;
    }

    /// <summary>Writes the per-enum lookup functions and, when a call site needs it, the dispatcher
    /// ha_enum_object_string(ctx, object, format).</summary>
    private void EmitEnumStrings(StringBuilder output)
    {
        // For each enum, two functions that switch on a table index: ha_enum_value_N returns the value as i64 and
        // ha_enum_name_N returns the name as a string object. An index outside the table raises
        // ArgumentOutOfRangeException (kind 8).
        foreach (var info in enumText.Values)
        {
            // Row number of the enum's type definition, the N of the symbols.
            int row = MetadataTokens.GetRowNumber(info.Type.EnumDefinition);
            // False writes the value function, true writes the name function.
            foreach (bool writeNames in new[] { false, true })
            {
                output.AppendLine(
                    $"define private {(writeNames ? "ptr" : "i64")} @ha_enum_{(writeNames ? "name" : "value")}_{row}(ptr %ctx, i32 %index) {{\nentry:\n  switch i32 %index, label %invalid ["
                );
                for (int i = 0; i < info.Names.Length; i++)
                    output.AppendLine($"    i32 {i}, label %item{i}");
                output.AppendLine("  ]");
                for (int i = 0; i < info.Names.Length; i++)
                {
                    var pair = info.Names[i];
                    output.AppendLine($"item{i}:");
                    if (writeNames)
                        output.AppendLine(
                            $"  %name{i} = call ptr @ha_string_literal(ptr %ctx, ptr @{literals[pair.Name]}, i32 {pair.Name.Length})\n  ret ptr %name{i}"
                        );
                    else
                        output.AppendLine($"  ret i64 {pair.Value}");
                }
                output.AppendLine(
                    $"invalid:\n  call void @ha_exception_raise(ptr %ctx, i32 8)\n  ret {(writeNames ? "ptr null" : "i64 0")}\n}}"
                );
            }
        }
        if (!enumObjectString)
            return;
        output.AppendLine("define private ptr @ha_enum_object_string(ptr %ctx, ptr %object, ptr %format) {\nentry:");
        // Counter that keeps the labels and value names of the successive type tests unique.
        int index = 0;
        // Boxed enums: read the value from the box (field 1 of the box struct), widen it to 64 bits and call the
        // enum's formatter with the format string.
        foreach (var info in enumText.Values.Where(candidate => boxedValues.Contains(candidate.Type)))
        {
            var enumType = info.Type;
            output.AppendLine(
                $"  %match{index} = call i32 @ha_object_type_equals(ptr %object, ptr @{BoxSymbol(enumType)}_info)\n  %ok{index} = icmp ne i32 %match{index}, 0\n  br i1 %ok{index}, label %hit{index}, label %next{index}\nhit{index}:\n  %address{index} = getelementptr %{BoxSymbol(enumType)}, ptr %object, i32 0, i32 1\n  %value{index} = load {enumType.Llvm}, ptr %address{index}, align 4"
            );
            string value = $"%value{index}";
            if (enumType.Bits != 64)
            {
                output.AppendLine($"  %bits{index} = zext i32 {value} to i64");
                value = $"%bits{index}";
            }
            output.AppendLine(
                $"  %result{index} = call ptr @{info.Formatter!.Symbol}(ptr %ctx, i64 {value}, ptr %format)\n  ret ptr %result{index}\nnext{index}:"
            );
            index++;
        }
        // A string is its own text.
        output.AppendLine(
            $"  %isstring = call i32 @ha_object_type_equals(ptr %object, ptr @ha_string_type)\n  %string = icmp ne i32 %isstring, 0\n  br i1 %string, label %stringvalue, label %other\nstringvalue:\n  ret ptr %object\nother:"
        );
        // Types that have a ToString override, and boxed integers and floating-point numbers.
        foreach (
            var actual in ReferenceCandidates()
                .Where(candidate =>
                    stringOverrides.GetValueOrDefault(candidate) != null
                    || candidate.Kind == TypeKind.Boxed
                        && (candidate.Element!.IsInteger || candidate.Element.IsFloat)
                        && !candidate.Element.IsEnum
                )
        )
        {
            // For a box the value type inside it, otherwise the type itself.
            var type = actual.Kind == TypeKind.Boxed ? actual.Element! : actual;
            output.AppendLine(
                $"  %match{index} = call i32 @ha_object_type_equals(ptr %object, ptr {TypeInfo(actual)})\n  %ok{index} = icmp ne i32 %match{index}, 0\n  br i1 %ok{index}, label %hit{index}, label %next{index}\nhit{index}:"
            );
            EmitUnsupportedDateFormat(output, type, index);
            // The type has a ToString override. For a box the receiver passed to it is a by-ref pair that points at
            // the value inside the box.
            if (stringOverrides.GetValueOrDefault(actual) is { } custom)
            {
                string receiver =
                    actual.Kind == TypeKind.Boxed
                        ? EmitBoxedReceiver(output, actual, "%object", "string" + index)
                        : "%object";
                output.AppendLine(
                    $"  %result{index} = call ptr @{custom.Symbol}(ptr %ctx, {custom.Arguments[0].Llvm} {receiver})\n  ret ptr %result{index}"
                );
            }
            else
            {
                // No override, so this is a boxed number: load the value from the box.
                output.AppendLine(
                    $"  %address{index} = getelementptr %{BoxSymbol(type)}, ptr %object, i32 0, i32 1\n  %value{index} = load {type.Llvm}, ptr %address{index}, align 4"
                );
                // float and double: the FloatingFormat helper takes the value and the format string.
                if (type.IsFloat)
                    output.AppendLine(
                        $"  %result{index} = call ptr @{floatingFormatters[type].Symbol}(ptr %ctx,{type.Llvm} %value{index},ptr %format)"
                    );
                else
                {
                    // With a non-null format string the integer is formatted by its IntegerFormat helper. A null
                    // format continues below.
                    if (objectIntegerFormatters.TryGetValue(type, out var formatter))
                    {
                        output.AppendLine(
                            $"  %hasformat{index} = icmp ne ptr %format, null\n  br i1 %hasformat{index}, label %formatted{index}, label %defaultformat{index}\nformatted{index}:\n  %formatted_result{index} = call ptr @{formatter.Symbol}(ptr %ctx, {type.Llvm} %value{index}, ptr %format)\n  ret ptr %formatted_result{index}\ndefaultformat{index}:"
                        );
                    }
                    // Boolean: the literal "True" (4 characters) or "False" (5 characters).
                    if (type.Kind == TypeKind.Boolean)
                    {
                        output.AppendLine(
                            $"  %condition{index} = icmp ne i32 %value{index}, 0\n  %text{index} = select i1 %condition{index}, ptr @{literals["True"]}, ptr @{literals["False"]}\n  %length{index} = select i1 %condition{index}, i32 4, i32 5\n  %result{index} = call ptr @ha_string_literal(ptr %ctx, ptr %text{index}, i32 %length{index})"
                        );
                    }
                    // Char: a string of one character.
                    else if (type.Kind == TypeKind.Char)
                        output.AppendLine(
                            $"  %result{index} = call ptr @ha_string_repeat(ptr %ctx, i32 %value{index}, i32 1)"
                        );
                    // Unsigned integers held in 32 bits are zero-extended and printed as unsigned 64-bit numbers.
                    else if (
                        type.Kind is TypeKind.UInt32 or TypeKind.UInt16 or TypeKind.Byte
                        || type.Kind == TypeKind.NativeUInt && type.Bits == 32
                    )
                        output.AppendLine(
                            $"  %wide{index} = zext i32 %value{index} to i64\n  %result{index} = call ptr @ha_uint64_string(ptr %ctx, i64 %wide{index})"
                        );
                    // The remaining integers use the runtime function for unsigned 64-bit, signed 64-bit or signed
                    // 32-bit numbers.
                    else
                        output.AppendLine(
                            $"  %result{index} = call ptr @{(type.Kind is TypeKind.UInt64 or TypeKind.NativeUInt ? "ha_uint64_string" : type.Bits == 64 ? "ha_int64_string" : "ha_int32_string")}(ptr %ctx, {type.Llvm} %value{index})"
                        );
                }
                output.AppendLine($"  ret ptr %result{index}");
            }
            output.AppendLine($"next{index}:");
            index++;
        }
        // Exception objects (any type derived from System.Exception) are formatted by the exception text formatter.
        if (exceptionTextFormatter is { } exceptionFormatter)
        {
            output.AppendLine(
                $"  %isexception = call i32 @ha_object_is(ptr %object, ptr {TypeInfo(CliType.Exception)})\n  %exception = icmp ne i32 %isexception, 0\n  br i1 %exception, label %exceptionvalue, label %afterexception\nexceptionvalue:\n  %exceptiontext = call ptr @{exceptionFormatter.Symbol}(ptr %ctx, ptr %object)\n  ret ptr %exceptiontext\nafterexception:"
            );
        }
        // Types without an override return their display name.
        foreach (
            var (actual, name) in defaultTypeNames.Where(entry => stringOverrides.GetValueOrDefault(entry.Key) == null)
        )
        {
            output.AppendLine(
                $"  %match{index} = call i32 @ha_object_type_equals(ptr %object, ptr {TypeInfo(actual)})\n  %ok{index} = icmp ne i32 %match{index}, 0\n  br i1 %ok{index}, label %hit{index}, label %next{index}\nhit{index}:"
            );
            EmitUnsupportedDateFormat(output, actual.Kind == TypeKind.Boxed ? actual.Element! : actual, index);
            output.AppendLine(
                $"  %name{index} = call ptr @ha_string_literal(ptr %ctx, ptr @{literals[name]}, i32 {name.Length})\n  ret ptr %name{index}\nnext{index}:"
            );
            index++;
        }
        // A plain System.Object returns "System.Object" (13 characters). Any other object raises
        // NotSupportedException (kind 13).
        output.AppendLine(
            $"  %base = call i32 @ha_object_type_equals(ptr %object, ptr @ha_base_object_info)\n  %isbase = icmp ne i32 %base, 0\n  br i1 %isbase, label %basename, label %unsupported\nbasename:\n  %base_text = call ptr @ha_string_literal(ptr %ctx, ptr @{literals["System.Object"]}, i32 13)\n  ret ptr %base_text\nunsupported:"
        );
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 13)\n  ret ptr null\n}");
    }

    /// <summary>Inside one type test of the dispatcher, raises NotSupportedException (kind 13) when a DateTime or
    /// TimeSpan is given a non-null format string. Nothing is written unless formatted object output is in use. With
    /// a null format, execution continues with the code written after this call.</summary>
    /// <param name="output">The module text being written.</param>
    /// <param name="type">The type the enclosing test matched.</param>
    /// <param name="index">The label counter of the enclosing type test.</param>
    private void EmitUnsupportedDateFormat(StringBuilder output, CliType type, int index)
    {
        if (
            !compositeObjectFormats
            || type.Definition.IsNil
            || TypeName(type.Definition) is not ("System.DateTime" or "System.TimeSpan")
        )
            return;
        output.AppendLine(
            $"  %dateformat{index} = icmp ne ptr %format, null\n  br i1 %dateformat{index}, label %dateformat_unsupported{index}, label %dateformat_default{index}\ndateformat_unsupported{index}:\n  call void @ha_exception_raise(ptr %ctx, i32 13)\n  ret ptr null\ndateformat_default{index}:"
        );
    }
}
