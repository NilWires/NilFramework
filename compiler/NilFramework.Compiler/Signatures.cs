// Translation of metadata signatures into the compiler's type model.
//
// System.Reflection.Metadata decodes a signature blob (of a method, field, local variable list or type
// specification) by calling back into an ISignatureTypeProvider for every type it meets. Signatures is that
// provider for the compiler: each callback returns the CliType (CompilationModel.cs) that represents the type,
// or throws a CompilationException when the type is outside the supported profile. AotCompiler keeps one
// instance in its `signatures` field and passes it to its DecodeSignature calls.
//
// The instance also owns two caches that give types their identity: constructed generic types (Construct) and
// delegate types.
using System.Collections.Immutable;
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

/// <summary>
/// Signature type provider that maps metadata types to <see cref="CliType"/>. The generic context passed to
/// the decoder is a <see cref="GenericContext"/> (or null where no generic parameter can occur) and supplies the
/// types substituted for generic parameters, so decoded signatures are always fully instantiated.
/// </summary>
/// <param name="objects">
/// Whether the object profile is enabled. Without it only Int32, Boolean and Void are accepted and every other
/// type is rejected.
/// </param>
/// <param name="maxGenericTypes">Upper bound on the number of distinct constructed generic types.</param>
/// <param name="pointerBits">Width of IntPtr and UIntPtr on the target, 32 or 64.</param>
internal sealed class Signatures(bool objects, int maxGenericTypes = 128, int pointerBits = 32)
    : ISignatureTypeProvider<CliType, object?>
{
    /// <summary>Maps a primitive element type of a signature (int, bool, object, string, ...).</summary>
    public CliType GetPrimitiveType(PrimitiveTypeCode code) =>
        code switch
        {
            // The three types of the minimal profile.
            PrimitiveTypeCode.Int32 => CliType.Int32,
            PrimitiveTypeCode.Boolean => CliType.Boolean,
            PrimitiveTypeCode.Void => CliType.Void,
            // Everything else requires the object profile. TypedReference is not supported at all.
            PrimitiveTypeCode.Object when objects => CliType.Object,
            PrimitiveTypeCode.String when objects => CliType.String,
            PrimitiveTypeCode.Char when objects => CliType.Char,
            PrimitiveTypeCode.Byte when objects => CliType.Byte,
            PrimitiveTypeCode.UInt16 when objects => CliType.UInt16,
            PrimitiveTypeCode.UInt32 when objects => CliType.UInt32,
            PrimitiveTypeCode.Int64 when objects => CliType.Int64,
            PrimitiveTypeCode.UInt64 when objects => CliType.UInt64,
            PrimitiveTypeCode.Int16 when objects => CliType.Int16,
            PrimitiveTypeCode.SByte when objects => CliType.SByte,
            PrimitiveTypeCode.Single when objects => CliType.Single,
            PrimitiveTypeCode.Double when objects => CliType.Double,
            PrimitiveTypeCode.IntPtr when objects => CliType.Native(pointerBits),
            PrimitiveTypeCode.UIntPtr when objects => CliType.Native(pointerBits, true),
            _ => throw new CompilationException($"Type {code} is outside the active profile"),
        };

    /// <summary>Common rejection for every signature construct the compiler does not support.</summary>
    private static CliType Unsupported() => throw new CompilationException("Type is outside the active profile");

    /// <summary>Multi-dimensional and non-zero-based arrays are not supported.</summary>
    public CliType GetArrayType(CliType elementType, ArrayShape shape) => Unsupported();

    /// <summary>
    /// A managed pointer (ref, in, out) to <paramref name="elementType"/>. A pointer to a pointer and a pointer
    /// to void are rejected.
    /// </summary>
    public CliType GetByReferenceType(CliType elementType) =>
        objects && !elementType.IsByRef && elementType != CliType.Void
            ? new(TypeKind.ByRef, Element: elementType)
            : Unsupported();

    /// <summary>Function pointer types are not supported.</summary>
    public CliType GetFunctionPointerType(MethodSignature<CliType> signature) => Unsupported();

    /// <summary>
    /// Every constructed generic type created so far, keyed by its definition and the text of its type
    /// arguments. <see cref="CliType"/> is a record whose GenericArguments array compares by reference, so two
    /// instantiations are equal only when they are the same cached instance; all code must obtain constructed
    /// types through <see cref="Construct"/>.
    /// </summary>
    private readonly Dictionary<string, CliType> constructed = [];

    /// <summary>
    /// Returns the unique <see cref="CliType"/> for a generic type definition closed over the given arguments,
    /// creating it on first use.
    /// </summary>
    /// <param name="genericType">The open type as produced by GetTypeFromDefinition.</param>
    /// <param name="arguments">Type arguments; an empty list returns <paramref name="genericType"/> itself.</param>
    /// <exception cref="CompilationException">The instance budget is exhausted.</exception>
    internal CliType Construct(CliType genericType, IReadOnlyList<CliType> arguments)
    {
        if (arguments.Count == 0)
            return genericType;
        string key =
            genericType.Definition.GetHashCode()
            + ":"
            + string.Join(";", arguments.Select(argument => argument.ToString()));
        if (constructed.TryGetValue(key, out var result))
            return result;
        // Each instantiation produces its own layout and code, so their number is bounded explicitly.
        if (constructed.Count >= maxGenericTypes)
            throw new CompilationException(
                $"Generic type instance budget exceeded ({maxGenericTypes}) while constructing {genericType}; adjust --max-generic-types explicitly"
            );
        // Token becomes the 1-based serial number of the instantiation. CliType.Symbol appends it ("_g<n>") to
        // give each instantiation its own name in the generated IR.
        result = genericType with { GenericArguments = arguments.ToArray(), Token = constructed.Count + 1 };
        constructed.Add(key, result);
        return result;
    }

    /// <summary>A generic instantiation such as List&lt;int&gt; found in a signature.</summary>
    public CliType GetGenericInstantiation(CliType genericType, ImmutableArray<CliType> typeArguments) =>
        objects ? Construct(genericType, typeArguments) : Unsupported();

    /// <summary>Number of distinct constructed generic types, reported in the compilation statistics.</summary>
    internal int ConstructedTypeCount => constructed.Count;

    /// <summary>
    /// A generic method parameter (!!index in IL), replaced by the method type argument of the context.
    /// Rejected when the context supplies no argument at that position.
    /// </summary>
    public CliType GetGenericMethodParameter(object? context, int index) =>
        objects && context is GenericContext genericContext && index >= 0 && index < genericContext.Methods.Length
            ? genericContext.Methods[index]
            : Unsupported();

    /// <summary>
    /// A generic type parameter (!index in IL), replaced by the type argument of the context's declaring type.
    /// Rejected when the context supplies no argument at that position.
    /// </summary>
    public CliType GetGenericTypeParameter(object? context, int index) =>
        objects && context is GenericContext genericContext && index >= 0 && index < genericContext.Types.Length
            ? genericContext.Types[index]
            : Unsupported();

    /// <summary>
    /// A type with a custom modifier (modreq/modopt). The only accepted combination is a managed pointer
    /// modified by InAttribute or IsReadOnlyAttribute, which is how C# encodes "in" parameters and "ref readonly"
    /// returns; it yields the pointer type marked read-only. GetTypeFromReference produces the
    /// <see cref="TypeKind.ReadOnlyModifier"/> marker for those two attribute types.
    /// </summary>
    public CliType GetModifiedType(CliType modifier, CliType unmodifiedType, bool required) =>
        modifier.Kind == TypeKind.ReadOnlyModifier && unmodifiedType.IsByRef
            ? unmodifiedType with
            {
                ReadOnly = true,
            }
            : Unsupported();

    /// <summary>Pinned locals are not supported.</summary>
    public CliType GetPinnedType(CliType elementType) => Unsupported();

    /// <summary>Unmanaged pointer types are not supported.</summary>
    public CliType GetPointerType(CliType elementType) => Unsupported();

    /// <summary>
    /// A single-dimensional zero-based array (T[]). The element may be a reference type, a struct, an integer
    /// (which includes Boolean, Char and enums) or a floating-point type.
    /// </summary>
    public CliType GetSZArrayType(CliType elementType) =>
        objects
        && (
            elementType.IsReference
            || elementType.Kind == TypeKind.ValueType
            || elementType.IsInteger
            || elementType.IsFloat
        )
            ? new(TypeKind.Array, Element: elementType)
            : Unsupported();

    /// <summary>The type of each delegate type definition seen so far, without type arguments.</summary>
    private readonly Dictionary<TypeDefinitionHandle, CliType> delegateTypes = [];

    /// <summary>
    /// Delegate definitions that have generic parameters. Their entry in <see cref="delegateTypes"/> is the open
    /// type, which never exists as an object; only its instantiations in <see cref="constructed"/> do.
    /// </summary>
    private readonly HashSet<TypeDefinitionHandle> openDelegates = [];

    /// <summary>
    /// Every delegate type defined in the assembly that an object can have: the non-generic delegate types plus
    /// the constructed instantiations of generic ones. The built-in Action and PinChangeEventHandler are not
    /// included; callers append them.
    /// </summary>
    internal IEnumerable<CliType> DelegateInstances =>
        delegateTypes
            .Where(entry => !openDelegates.Contains(entry.Key))
            .Select(entry => entry.Value)
            .Concat(constructed.Values.Where(type => type.Kind == TypeKind.Delegate));

    /// <summary>
    /// Maps a type defined in the compiled assembly. Delegates and enums are recognized by their base type and
    /// get a special representation; any other definition becomes a plain class or struct type.
    /// </summary>
    /// <param name="rawTypeKind">
    /// The <see cref="SignatureTypeKind"/> from the signature (class or value type). It decides between
    /// <see cref="TypeKind.Reference"/> and <see cref="TypeKind.ValueType"/> for plain types.
    /// </param>
    public CliType GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var definition = reader.GetTypeDefinition(handle);
        var parentHandle = definition.BaseType;
        // Delegates and enums derive from System.MulticastDelegate and System.Enum, which are referenced by
        // TypeRef.
        if (objects && parentHandle.Kind == HandleKind.TypeReference)
        {
            var parent = reader.GetTypeReference((TypeReferenceHandle)parentHandle);
            if (reader.GetString(parent.Namespace) == "System")
            {
                if (reader.GetString(parent.Name) == "MulticastDelegate")
                {
                    // The GPIO pin change handler is a built-in delegate implemented by the runtime.
                    if (
                        reader.GetString(definition.Namespace) == "System.Device.Gpio"
                        && reader.GetString(definition.Name) == "PinChangeEventHandler"
                    )
                        return CliType.PinCallback;
                    if (delegateTypes.TryGetValue(handle, out var cached))
                        return cached;
                    if (definition.GetGenericParameters().Count != 0)
                        openDelegates.Add(handle);
                    // Read only the start of the Invoke signature: the header and, for a non-generic method,
                    // the parameter count that follows it.
                    var invokeMethod = definition
                        .GetMethods()
                        .Select(reader.GetMethodDefinition)
                        .Single(method => reader.GetString(method.Name) == "Invoke");
                    var blob = reader.GetBlobReader(invokeMethod.Signature);
                    var header = blob.ReadSignatureHeader();
                    if (header.IsGeneric)
                        return Unsupported();
                    // The number of parameters of Invoke is stored in Token of the delegate type.
                    int arity = blob.ReadCompressedInteger();
                    // Validate the Invoke signature only after closing generic arguments.
                    var result = new CliType(TypeKind.Delegate, handle, Token: arity);
                    delegateTypes.Add(handle, result);
                    return result;
                }
                if (reader.GetString(parent.Name) == "Enum")
                {
                    // An enum is represented by its underlying integer type, which is the type of its single
                    // instance field "value__".
                    var fields = definition
                        .GetFields()
                        .Select(reader.GetFieldDefinition)
                        .Where(field => reader.GetString(field.Name) == "value__")
                        .ToArray();
                    if (fields.Length != 1)
                        return Unsupported();
                    var underlying = fields[0].DecodeSignature(this, null);
                    // The enum's identity is kept in Token as -1000 minus the row number of its definition:
                    // CliType.IsEnum tests for Token < -1000 and CliType.EnumDefinition recovers the handle.
                    return underlying.IsInteger && underlying.Kind is not (TypeKind.Boolean or TypeKind.Char)
                        ? underlying with
                        {
                            Token = -1000 - System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(handle),
                        }
                        : Unsupported();
                }
            }
        }
        // A plain class, interface or struct.
        return objects
            ? new(rawTypeKind == (byte)SignatureTypeKind.ValueType ? TypeKind.ValueType : TypeKind.Reference, handle)
            : Unsupported();
    }

    /// <summary>
    /// Maps a type that the assembly references instead of defining. Only a fixed set is accepted: the two
    /// read-only modifier attributes, profile contract types whose definition is present in the assembly under
    /// another identity, and the built-in System types listed at the end.
    /// </summary>
    /// <param name="rawTypeKind">
    /// The <see cref="SignatureTypeKind"/> from the signature; 0 (unknown) when the reference is decoded as a
    /// custom modifier.
    /// </param>
    public CliType GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeReference(handle);
        string ns = reader.GetString(type.Namespace),
            name = reader.GetString(type.Name);
        // The modifier types of "in" parameters and "ref readonly" returns. The marker returned here is
        // consumed by GetModifiedType and never appears in a decoded signature.
        if (
            rawTypeKind == 0
            && (
                ns == "System.Runtime.InteropServices" && name == "InAttribute"
                || ns == "System.Runtime.CompilerServices" && name == "IsReadOnlyAttribute"
            )
        )
            return new(TypeKind.ReadOnlyModifier);
        // Profile contract types (ResolverContext.IsProfileContract lists them: System.Type, Nullable`1, the
        // Action and Func families and others) are implemented by a type definition inside the compiled
        // assembly. ProfileContractName gives the contract name a local definition stands for, which differs
        // from its own name for NilFramework.CompilerServices.RuntimeType (System.Type) and RuntimeTypeHandle.
        // Search the definitions for the one that stands for the referenced name and use it.
        if (objects && NilFramework.Experiments.DotNetTypeSystem.ResolverContext.IsProfileContract(ns, name))
            foreach (var local in reader.TypeDefinitions)
            {
                var definition = reader.GetTypeDefinition(local);
                if (
                    NilFramework.Experiments.DotNetTypeSystem.ResolverContext.ProfileContractName(
                        reader.GetString(definition.Namespace),
                        reader.GetString(definition.Name)
                    )
                    == ns + "." + name
                )
                {
                    // When the local definition is a struct, the kind recorded in the signature is
                    // overridden with ValueType; otherwise the signature's kind is passed on.
                    bool isValueType =
                        definition.BaseType.Kind == HandleKind.TypeReference
                        && reader.GetString(reader.GetTypeReference((TypeReferenceHandle)definition.BaseType).Name)
                            == "ValueType"
                        && reader.GetString(reader.GetTypeReference((TypeReferenceHandle)definition.BaseType).Namespace)
                            == "System";
                    return GetTypeFromDefinition(
                        reader,
                        local,
                        isValueType ? (byte)SignatureTypeKind.ValueType : rawTypeKind
                    );
                }
            }
        // Rejection that names the offending type.
        CliType Outside() =>
            throw new CompilationException(
                $"External type {reader.GetString(type.Namespace)}.{reader.GetString(type.Name)} is outside the active profile"
            );
        // All remaining supported references are in the System namespace.
        if (!objects || reader.GetString(type.Namespace) != "System")
            return Outside();
        // The built-in exception classes (Exception, ArgumentException, ...).
        if (ExceptionTypes.Resolve(reader.GetString(type.Name)) is { } exception)
            return exception;
        // Built-in types with a fixed representation. EventArgs and Delegate have no representation of their
        // own and are treated as Object.
        return reader.GetString(type.Name) switch
        {
            "IntPtr" => CliType.Native(pointerBits),
            "UIntPtr" => CliType.Native(pointerBits, true),
            "Int64" => CliType.Int64,
            "UInt64" => CliType.UInt64,
            "Int16" => CliType.Int16,
            "SByte" => CliType.SByte,
            "Single" => CliType.Single,
            "Double" => CliType.Double,
            "Action" => CliType.Action,
            "EventArgs" => CliType.Object,
            "Delegate" => CliType.Object,
            "Object" => CliType.Object,
            "String" => CliType.String,
            "Int32" => CliType.Int32,
            "IDisposable" => CliType.Disposable,
            "ValueType" => CliType.ValueTypeBase,
            "Enum" => CliType.EnumBase,
            "Array" => CliType.ArrayBase,
            "RuntimeFieldHandle" => CliType.DataHandle,
            "UInt16" => CliType.UInt16,
            "UInt32" => CliType.UInt32,
            "Char" => CliType.Char,
            "Byte" => CliType.Byte,
            "Boolean" => CliType.Boolean,
            _ => Outside(),
        };
    }

    /// <summary>
    /// A type given by a TypeSpec row (a nested signature, typically a generic instantiation): decoded
    /// recursively with the same generic context.
    /// </summary>
    public CliType GetTypeFromSpecification(
        MetadataReader reader,
        object? context,
        TypeSpecificationHandle handle,
        byte rawTypeKind
    ) => objects ? reader.GetTypeSpecification(handle).DecodeSignature(this, context) : Unsupported();
}
