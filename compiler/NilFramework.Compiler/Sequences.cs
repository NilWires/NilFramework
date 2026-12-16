// Arrays, strings and constant data. The runtime calls arrays and strings "sequences": both start with the
// HaSequence header (type descriptor, length, flags) of runtime/include/nilframework_runtime.h.
//
// This part of AotCompiler
//   - resolves the metadata tokens of ldtoken, newarr, ldstr and the element instructions into CliType values;
//   - recognizes calls that are not compiled as managed calls (RuntimeIntrinsic): Intrinsic() asks the recognizers
//     of the other files first and then handles System.Object, System.Array, System.String and the ToString of
//     the primitive types itself;
//   - computes the size, alignment and LLVM storage type of array elements;
//   - emits the declarations of the runtime sequence functions, one type descriptor per array type, the UTF-16
//     data of string literals and the bytes of array initializers.
//
// Discovery (AotCompiler.cs), the IL verifier (IlVerifier.cs) and the emitter (LlvmEmitter.cs) all call the token
// helpers for the same instruction, so these helpers register what they find only once.
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

/// <summary>
/// A call that is not compiled as a call of a managed method. The emitter (LlvmEmitter.cs) pops
/// <paramref name="Arguments"/>, then either calls the runtime function <paramref name="Runtime"/> with the context
/// pointer in front of the arguments, or produces the result with inline LLVM selected by <paramref name="Special"/>.
/// </summary>
/// <param name="Runtime">Symbol of the function to call. Empty when the result is computed inline.</param>
/// <param name="Arguments">Types of the values taken from the evaluation stack, the receiver first.</param>
/// <param name="Result">Type of the value pushed afterwards; <see cref="CliType.Void"/> when there is none.</param>
/// <param name="Receiver">
/// True when <c>Arguments[0]</c> is the <c>this</c> of an instance method. Only such an intrinsic may be reached
/// with callvirt, and the emitter checks the receiver for null unless <paramref name="Special"/> does it itself.
/// </param>
/// <param name="Constructor">True when the call site has to be a newobj and the result is the created object.</param>
/// <param name="Special">
/// Tag that tells the emitter to prepare the arguments differently or to emit inline code instead of the call.
/// Empty for a plain call.
/// </param>
/// <param name="ExceptionKind">
/// For exception intrinsics, the runtime exception kind (HA_EX_* in nilframework_runtime.h). Some other Special
/// kinds reuse the field for an integer of their own: "enum_constant" for the constant that is the result,
/// "type_metadata_known" for a type metadata id.
/// </param>
/// <param name="NullableResult">
/// True when a null reference is a valid result. Otherwise the emitter checks a reference result for null.
/// </param>
internal sealed record RuntimeIntrinsic(
    string Runtime,
    CliType[] Arguments,
    CliType Result,
    bool Receiver = false,
    bool Constructor = false,
    string Special = "",
    int ExceptionKind = 0,
    bool NullableResult = false
);

public sealed partial class AotCompiler
{
    /// <summary>
    /// Every array type that needs a type descriptor, with the symbol of that descriptor (<c>ha_array_N</c>).
    /// Entries are added during discovery and verification; <see cref="EmitSequenceGlobals"/> emits them.
    /// </summary>
    private readonly Dictionary<CliType, string> arrays = [];

    /// <summary>
    /// Every string whose characters the generated code refers to, with the symbol of its UTF-16 constant
    /// (<c>ha_literal_N</c>). Besides ldstr operands it holds texts the compiler itself needs, such as type names.
    /// </summary>
    private readonly Dictionary<string, string> literals = new(StringComparer.Ordinal);

    /// <summary>
    /// Constant data of array initializers, keyed by the token of the field that holds it. The C# compiler stores
    /// the bytes of <c>new int[] { 1, 2, 3 }</c> in a field with an RVA and passes that field to
    /// RuntimeHelpers.InitializeArray; each such field becomes the constant <c>ha_blob_N</c>.
    /// </summary>
    private readonly Dictionary<int, (string Symbol, byte[] Bytes)> blobs = [];

    /// <summary>
    /// Resolves the operand of ldtoken and returns the type the instruction pushes. A type token yields the
    /// RuntimeTypeHandle struct of the framework and registers the type for type metadata. A field token has to
    /// name a field with initial data: its bytes are recorded in <see cref="blobs"/> and the result is a
    /// <see cref="TypeKind.DataHandle"/> whose Token is the field token.
    /// </summary>
    internal CliType DataToken(Instruction instruction)
    {
        if (!objects)
            throw new CompilationException("Data handles require the object profile");
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // typeof(T): the value is produced by the type handle factory, so its return type is the pushed type.
        if (token.Kind is HandleKind.TypeDefinition or HandleKind.TypeReference or HandleKind.TypeSpecification)
            return TypeTokenFactory(instruction).Factory.Signature.ReturnType;
        if (token.Kind != HandleKind.FieldDefinition)
            throw new CompilationException("Only type and RVA field tokens are supported");
        if (!blobs.ContainsKey(instruction.Operand))
        {
            // The size of the data is not stored with the RVA; it follows from the type of the field, which is
            // read directly from the field signature blob (ECMA-335 II.23.2.4).
            var field = metadata.GetFieldDefinition((FieldDefinitionHandle)token);
            var signature = metadata.GetBlobReader(field.Signature);
            // 0x06 is the FIELD calling convention byte that starts every field signature.
            if (signature.ReadByte() != 0x06)
                throw new CompilationException("Invalid RVA field signature");
            int elementTypeCode = signature.ReadByte();
            int size;
            if (elementTypeCode == 0x11)
            {
                // ELEMENT_TYPE_VALUETYPE followed by a TypeDefOrRef coded index: the low two bits select the
                // table (0 is TypeDef), the rest is the row. Only a struct defined in this assembly is accepted;
                // the C# compiler declares one with an explicit size for each initializer length.
                int codedIndex = signature.ReadCompressedInteger();
                if ((codedIndex & 3) != 0)
                    throw new CompilationException("Unsupported RVA initializer type");
                size = metadata
                    .GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(codedIndex >> 2))
                    .GetLayout()
                    .Size;
            }
            else
                // An initializer of 1, 2, 4 or 8 bytes is stored in a field of a primitive type of that size.
                size = elementTypeCode switch
                {
                    // boolean, int8, uint8
                    0x02 or 0x04 or 0x05 => 1,
                    // char, int16, uint16
                    0x03 or 0x06 or 0x07 => 2,
                    // int32, uint32, float32
                    0x08 or 0x09 or 0x0c => 4,
                    // int64, uint64, float64
                    0x0a or 0x0b or 0x0d => 8,
                    _ => 0,
                };
            if (signature.RemainingBytes != 0)
                throw new CompilationException("Unsupported RVA initializer signature");
            int rva = field.GetRelativeVirtualAddress();
            // A field without an RVA has no data. 1048576 bytes (1 MiB) is the largest initializer accepted.
            if (rva == 0 || size <= 0 || size > 1048576)
                throw new CompilationException("Invalid or oversized RVA initializer");
            blobs.Add(
                instruction.Operand,
                ("ha_blob_" + blobs.Count, pe.GetSectionData(rva).GetContent(0, size).ToArray())
            );
        }
        return new(TypeKind.DataHandle, Token: instruction.Operand);
    }

    /// <summary>
    /// Resolves the type token operand of an instruction (newarr, box, castclass, ldelem, constrained, ...) to a
    /// <see cref="CliType"/>. Generic parameters in a type specification are replaced with the arguments of
    /// <see cref="activeMethod"/>.
    /// </summary>
    internal CliType TokenType(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind == HandleKind.TypeDefinition)
        {
            var type = metadata.GetTypeDefinition((TypeDefinitionHandle)token);
            // A bare definition token of a generic type names the open type, which has no layout.
            if (type.GetGenericParameters().Count != 0)
                throw new CompilationException("Open generic array element unsupported");
            // A struct or an enum defined in this assembly (its base is System.ValueType or System.Enum).
            // The result is the same DefinedType the switch below returns for any definition.
            if (type.BaseType.Kind == HandleKind.TypeReference)
            {
                var parent = metadata.GetTypeReference((TypeReferenceHandle)type.BaseType);
                if (
                    metadata.GetString(parent.Namespace) == "System"
                    && metadata.GetString(parent.Name) is "ValueType" or "Enum"
                )
                    return DefinedType((TypeDefinitionHandle)token);
            }
        }
        return token.Kind switch
        {
            HandleKind.TypeDefinition => DefinedType((TypeDefinitionHandle)token),
            // A type of another assembly: the signature decoder maps the names it knows to built-in types.
            HandleKind.TypeReference => signatures.GetTypeFromReference(
                metadata,
                (TypeReferenceHandle)token,
                (byte)SignatureTypeKind.Class
            ),
            // A constructed type (generic instance, array, generic parameter) in the context of the active method.
            HandleKind.TypeSpecification => metadata
                .GetTypeSpecification((TypeSpecificationHandle)token)
                .DecodeSignature(signatures, activeMethod?.Generic),
            _ => throw new CompilationException($"Invalid type token at IL_{instruction.Offset:x4}"),
        };
    }

    /// <summary>
    /// Returns the array type a newarr instruction creates and registers it in <see cref="arrays"/>, so that a
    /// type descriptor is emitted for it.
    /// </summary>
    internal CliType NewArrayType(Instruction instruction)
    {
        if (!objects)
            throw new CompilationException("Arrays require the object profile");
        var element = TokenType(instruction);
        // A ref struct may hold managed pointers, which must not be stored on the heap.
        if (IsByRefLike(element))
            throw new CompilationException("Ref-like values cannot be array elements");
        // Compute the layout of a struct element here: the array descriptor needs its size and reference offsets.
        if (element.Kind == TypeKind.ValueType)
            Layout(element);
        var type = signatures.GetSZArrayType(element);
        if (!arrays.ContainsKey(type))
            arrays.Add(type, "ha_array_" + arrays.Count);
        return type;
    }

    /// <summary>
    /// Returns the text of an ldstr operand. The operand is a user string token: the table number 0x70 in the
    /// high byte and the offset in the #US heap in the low three bytes.
    /// </summary>
    internal string Literal(Instruction instruction) =>
        metadata.GetUserString(MetadataTokens.UserStringHandle(instruction.Operand & 0xffffff));

    /// <summary>Makes sure the characters of <paramref name="text"/> are emitted as a constant.</summary>
    private void RememberLiteral(string text)
    {
        if (!literals.ContainsKey(text))
            literals.Add(text, "ha_literal_" + literals.Count);
    }

    /// <summary>
    /// The intrinsic for <c>bool.ToString()</c>. The receiver is a managed pointer to the value; the emitter loads
    /// it and passes the characters of "True" or "False" to <c>ha_string_literal</c>, so both are registered here.
    /// </summary>
    private RuntimeIntrinsic BooleanString()
    {
        RememberLiteral("True");
        RememberLiteral("False");
        return new(
            "ha_string_literal",
            [new(TypeKind.ByRef, Element: CliType.Boolean, ReadOnly: true)],
            CliType.String,
            true,
            Special: "bool_string"
        );
    }

    /// <summary>
    /// True when a field instruction reads <c>string.Empty</c> of the reference library. Such an ldsfld is
    /// compiled as the literal "" instead of a static field access.
    /// </summary>
    internal bool IsStringEmpty(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (!objects || token.Kind != HandleKind.MemberReference)
            return false;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        return IsStringType(member.Parent)
            && metadata.GetString(member.Name) == "Empty"
            && member.DecodeFieldSignature(signatures, null) == CliType.String;
    }

    /// <summary>True when <paramref name="handle"/> is a reference to System.String of another assembly.</summary>
    private bool IsStringType(EntityHandle handle) =>
        handle.Kind == HandleKind.TypeReference
        && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)handle).Namespace) == "System"
        && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)handle).Name) == "String";

    /// <summary>
    /// Decides whether a call, callvirt or newobj instruction is an intrinsic and, if so, describes it. Returns
    /// null for a call that is compiled as a call of a managed method. The recognizers are asked in a fixed
    /// order and the first match wins. Several of them register what the intrinsic needs at emission time
    /// (literals, helper methods, flags that enable a generated function), so calling this has side effects.
    /// </summary>
    internal RuntimeIntrinsic? Intrinsic(Instruction instruction)
    {
        // Intrinsics exist only in the object profile.
        if (!objects)
            return null;
        // Recognizers defined in other files. Each returns null when the call is not one of its own.
        if (StringAlgorithmIntrinsic(instruction) is { } stringAlgorithm)
            return stringAlgorithm;
        if (FloatingIntrinsic(instruction) is { } floating)
            return floating;
        if (IntegerFormatIntrinsic(instruction) is { } integerFormat)
            return integerFormat;
        if (PrimitiveComparisonIntrinsic(instruction) is { } primitiveComparison)
            return primitiveComparison;
        if (InterlockedIntrinsic(instruction) is { } interlocked)
            return interlocked;
        if (WeakReferenceIntrinsic(instruction) is { } weakReference)
            return weakReference;
        if (RuntimeTypeIntrinsic(instruction) is { } runtimeType)
            return runtimeType;
        if (RuntimeEnumMetadataIntrinsic(instruction) is { } runtimeEnum)
            return runtimeEnum;
        if (NativeIntegerIntrinsic(instruction) is { } nativeInteger)
            return nativeInteger;
        if (ArrayListKnownTypeIntrinsic(instruction) is { } knownArray)
            return knownArray;
        if (MemberwiseCloneIntrinsic(instruction) is { } clone)
            return clone;
        if (ObjectTypeIntrinsic(instruction) is { } objectType)
            return objectType;
        if (ConstrainedObjectIntrinsic(instruction) is { } constrainedObject)
            return constrainedObject;
        if (ObjectEnumComparisonIntrinsic(instruction) is { } enumComparison)
            return enumComparison;
        if (UnicodeCaseIntrinsic(instruction) is { } casing)
            return casing;
        if (EnumHasFlagIntrinsic(instruction) is { } flag)
            return flag;
        if (ArrayAssignmentIntrinsic(instruction) is { } assignment)
            return assignment;
        if (ArrayConversionIntrinsic(instruction) is { } conversion)
            return conversion;
        if (NullableCompareIntrinsic(instruction) is { } nullableCompare)
            return nullableCompare;
        if (EnumTextIntrinsic(instruction) is { } enumIntrinsic)
            return enumIntrinsic;
        if (TypeTraitIntrinsic(instruction) is { } trait)
            return trait;
        // A constrained call of IDisposable.Dispose on a struct is resolved to the struct's own method
        // (Disposal.cs) and must not be taken for one of the intrinsics below.
        if (ConstrainedDisposalReceiver(activeMethod, instruction) != null)
            return null;
        // new object(): allocate an instance of the base object descriptor; there is no constructor body to run.
        if (instruction.Op == OpCodes.Newobj && IsObjectConstructor(instruction))
            return new("ha_alloc", [], CliType.Object, Constructor: true, Special: "object");
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // Recognizers that look at a method defined in this assembly or need the decoded token.
        if (
            instruction.Op == OpCodes.Call
            && token.Kind == HandleKind.MethodDefinition
            && NumericBitcastDefinition((MethodDefinitionHandle)token) is { } bitcast
        )
            return bitcast;
        if (GcIntrinsic(instruction, token) is { } collection)
            return collection;
        if (CallbackIntrinsic(instruction, token) is { } nativeCallback)
            return nativeCallback;
        if (DelegateIntrinsic(instruction, token) is { } callback)
            return callback;
        // Everything below is a member of a type of the reference library, which the IL names with a
        // member reference.
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (ObjectEqualityIntrinsic(member, instruction.Op == OpCodes.Call) is { } equality)
            return equality;
        if (NumericIntrinsic(member) is { } numeric)
            return numeric;
        if (DisposalIntrinsic(member) is { } disposal)
            return disposal;
        if (ExceptionIntrinsic(member, instruction.Op == OpCodes.Call) is { } exception)
        {
            // An exception constructor reached with call instead of newobj is the base constructor call of a
            // derived exception class. The object already exists, so the intrinsic becomes ha_exception_init,
            // which takes that object as an additional first argument and returns nothing.
            if (exception.Constructor && instruction.Op == OpCodes.Call)
                return exception with
                {
                    Runtime = "ha_exception_init",
                    Arguments = new[] { CliType.Exception }.Concat(exception.Arguments).ToArray(),
                    Result = CliType.Void,
                    Constructor = false,
                    Special = exception.Special + "_init",
                };
            return exception;
        }
        // RuntimeHelpers.InitializeArray(array, fieldHandle): copy the bytes of an initializer blob into a new
        // array. The emitter replaces the handle argument with the address of the blob and adds its length;
        // ha_array_initialize returns a status that the emitter checks.
        if (member.Parent.Kind == HandleKind.TypeReference)
        {
            var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (
                metadata.GetString(owner.Namespace) == "System.Runtime.CompilerServices"
                && metadata.GetString(owner.Name) == "RuntimeHelpers"
                && metadata.GetString(member.Name) == "InitializeArray"
            )
            {
                var initializeSignature = member.DecodeMethodSignature(signatures, null);
                if (
                    !initializeSignature.Header.IsInstance
                    && initializeSignature.ReturnType == CliType.Void
                    && initializeSignature.ParameterTypes.SequenceEqual(new[] { CliType.ArrayBase, CliType.DataHandle })
                )
                    return new(
                        "ha_array_initialize",
                        [CliType.ArrayBase, CliType.DataHandle],
                        CliType.Void,
                        Special: "initialize"
                    );
            }
        }
        // Members of System.Array. They are called on a reference whose element type is not known statically,
        // so most of them go to a function the compiler generates (the *Runtime() helpers return its name and
        // note that it is needed); that function finds out the array type at run time.
        if (member.Parent.Kind == HandleKind.TypeReference)
        {
            var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (metadata.GetString(owner.Namespace) == "System" && metadata.GetString(owner.Name) == "Array")
            {
                var arraySignature = member.DecodeMethodSignature(signatures, null);
                var parameters = arraySignature.ParameterTypes.ToArray();
                // Array.Length: the emitter reads the length field of the sequence header inline.
                if (
                    arraySignature.Header.IsInstance
                    && parameters.Length == 0
                    && arraySignature.ReturnType == CliType.Int32
                    && metadata.GetString(member.Name) == "get_Length"
                )
                    return new("ha_sequence_length", [CliType.ArrayBase], CliType.Int32, Receiver: true);
                // object GetValue(int): the element, boxed when it is a value (ArrayValues.cs).
                if (
                    arraySignature.Header.IsInstance
                    && arraySignature.GenericParameterCount == 0
                    && parameters.SequenceEqual(new[] { CliType.Int32 })
                    && arraySignature.ReturnType == CliType.Object
                    && metadata.GetString(member.Name) == "GetValue"
                )
                    return new(
                        ArrayGetValueRuntime(),
                        [CliType.ArrayBase, CliType.Int32],
                        CliType.Object,
                        Receiver: true,
                        NullableResult: true
                    );
                // void SetValue(object, int): store with the conversions Array.SetValue allows (ArrayAssignments.cs).
                if (
                    arraySignature.Header.IsInstance
                    && arraySignature.GenericParameterCount == 0
                    && parameters.SequenceEqual(new[] { CliType.Object, CliType.Int32 })
                    && arraySignature.ReturnType == CliType.Void
                    && metadata.GetString(member.Name) == "SetValue"
                )
                    return new(
                        ArraySetValueRuntime(),
                        [CliType.ArrayBase, CliType.Object, CliType.Int32],
                        CliType.Void,
                        Receiver: true
                    );
                // Rank, LongLength and the per-dimension queries (ArrayShape.cs). GetLength, GetLongLength,
                // GetLowerBound and GetUpperBound take the dimension index; the two LongLength forms return
                // a 64-bit value.
                if (arraySignature.Header.IsInstance && arraySignature.GenericParameterCount == 0)
                {
                    string shapeName = metadata.GetString(member.Name);
                    bool takesDimension =
                        shapeName is "GetLength" or "GetLongLength" or "GetLowerBound" or "GetUpperBound";
                    var result = shapeName is "get_LongLength" or "GetLongLength" ? CliType.Int64 : CliType.Int32;
                    if (
                        (takesDimension || shapeName is "get_Rank" or "get_LongLength")
                        && arraySignature.ReturnType == result
                        && parameters.SequenceEqual(takesDimension ? new[] { CliType.Int32 } : Array.Empty<CliType>())
                    )
                        return new(
                            ArrayShapeRuntime(shapeName),
                            new[] { CliType.ArrayBase }.Concat(parameters).ToArray(),
                            result,
                            Receiver: true,
                            Special: "array_shape"
                        );
                }
                // static void Clear(Array, int index, int length) (ArrayClear.cs).
                if (
                    arraySignature.ReturnType == CliType.Void
                    && metadata.GetString(member.Name) == "Clear"
                    && !arraySignature.Header.IsInstance
                    && parameters.SequenceEqual(new[] { CliType.ArrayBase, CliType.Int32, CliType.Int32 })
                )
                    return new(ArrayClearRuntime(), parameters, CliType.Void);
                // Array.Copy and Array.CopyTo (ArrayCopy.cs). The copy function always takes
                // (source, sourceIndex, target, targetIndex, count); the Special tag tells the emitter which of
                // these the call site supplies and which it has to fill in.
                if (
                    arraySignature.ReturnType == CliType.Void
                    && metadata.GetString(member.Name) == "Copy"
                    && !arraySignature.Header.IsInstance
                )
                {
                    // Copy(source, target, length): both indices are 0.
                    if (parameters.SequenceEqual(new[] { CliType.ArrayBase, CliType.ArrayBase, CliType.Int32 }))
                        return new(ArrayCopyRuntime(), parameters, CliType.Void, Special: "arraycopy3");
                    // Copy(source, sourceIndex, target, targetIndex, length): passed through unchanged.
                    if (
                        parameters.SequenceEqual(
                            new[] { CliType.ArrayBase, CliType.Int32, CliType.ArrayBase, CliType.Int32, CliType.Int32 }
                        )
                    )
                        return new(ArrayCopyRuntime(), parameters, CliType.Void, Special: "arraycopy5");
                }
                // source.CopyTo(target, index): the whole source, from index 0, with its length as the count.
                if (
                    arraySignature.ReturnType == CliType.Void
                    && metadata.GetString(member.Name) == "CopyTo"
                    && arraySignature.Header.IsInstance
                    && parameters.SequenceEqual(new[] { CliType.ArrayBase, CliType.Int32 })
                )
                    return new(
                        ArrayCopyRuntime(),
                        [CliType.ArrayBase, CliType.ArrayBase, CliType.Int32],
                        CliType.Void,
                        true,
                        Special: "arraycopyto"
                    );
            }
        }
        // Parameterless ToString of the primitive types. The receiver of an instance call on a primitive is a
        // managed pointer to the value, hence the read-only ByRef argument; the emitter loads the value from it.
        if (member.Parent.Kind == HandleKind.TypeReference)
        {
            var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (
                metadata.GetString(owner.Namespace) == "System"
                && metadata.GetString(owner.Name) == "Boolean"
                && metadata.GetString(member.Name) == "ToString"
            )
            {
                var toStringSignature = member.DecodeMethodSignature(signatures, null);
                if (
                    toStringSignature.Header.IsInstance
                    && toStringSignature.ParameterTypes.Length == 0
                    && toStringSignature.ReturnType == CliType.String
                )
                    return BooleanString();
            }
            // char.ToString() and the static char.ToString(char): a string of one character, made by
            // ha_string_repeat(character, 1). The emitter supplies the count.
            if (
                metadata.GetString(owner.Namespace) == "System"
                && metadata.GetString(owner.Name) == "Char"
                && metadata.GetString(member.Name) == "ToString"
            )
            {
                var toStringSignature = member.DecodeMethodSignature(signatures, null);
                if (toStringSignature.GenericParameterCount == 0 && toStringSignature.ReturnType == CliType.String)
                {
                    if (toStringSignature.Header.IsInstance && toStringSignature.ParameterTypes.Length == 0)
                        return new(
                            "ha_string_repeat",
                            [new(TypeKind.ByRef, Element: CliType.Char, ReadOnly: true)],
                            CliType.String,
                            true,
                            Special: "char_string"
                        );
                    if (
                        !toStringSignature.Header.IsInstance
                        && toStringSignature.ParameterTypes.SequenceEqual(new[] { CliType.Char })
                    )
                        return new("ha_string_repeat", [CliType.Char], CliType.String, Special: "char_string_value");
                }
            }
            // ToString() of the integer types. There are three runtime formatters; the emitter widens the loaded
            // value to the parameter type of the one chosen below.
            if (
                metadata.GetString(owner.Namespace) == "System"
                && metadata.GetString(owner.Name)
                    is "Byte"
                        or "SByte"
                        or "Int16"
                        or "UInt16"
                        or "UInt32"
                        or "Int32"
                        or "Int64"
                        or "UInt64"
                && metadata.GetString(member.Name) == "ToString"
            )
            {
                var toStringSignature = member.DecodeMethodSignature(signatures, null);
                if (
                    toStringSignature.Header.IsInstance
                    && toStringSignature.ParameterTypes.Length == 0
                    && toStringSignature.ReturnType == CliType.String
                )
                {
                    string numericName = metadata.GetString(owner.Name);
                    var number = numericName switch
                    {
                        "Byte" => CliType.Byte,
                        "SByte" => CliType.SByte,
                        "Int16" => CliType.Int16,
                        "UInt16" => CliType.UInt16,
                        "UInt32" => CliType.UInt32,
                        "Int32" => CliType.Int32,
                        "Int64" => CliType.Int64,
                        _ => CliType.UInt64,
                    };
                    // Int64 has its own formatter; UInt32 and UInt64 are formatted as unsigned 64-bit values;
                    // every other type fits a signed 32-bit value.
                    return new(
                        numericName == "Int64" ? "ha_int64_string"
                            : numericName is "UInt32" or "UInt64" ? "ha_uint64_string"
                            : "ha_int32_string",
                        [new(TypeKind.ByRef, Element: number, ReadOnly: true)],
                        CliType.String,
                        true,
                        Special: "integer_string"
                    );
                }
            }
        }
        // Members of System.String. Each test matches one overload exactly, by name, staticness, parameter
        // types and return type; an overload that is not listed is not an intrinsic.
        if (!IsStringType(member.Parent))
            return null;
        var signature = member.DecodeMethodSignature(signatures, null);
        string name = metadata.GetString(member.Name);
        var parameterTypes = signature.ParameterTypes.ToArray();
        bool instance = signature.Header.IsInstance;
        // True when the overload has exactly these parameter types.
        bool Args(params CliType[] types) => parameterTypes.SequenceEqual(types);
        var stringType = CliType.String;
        var intType = CliType.Int32;
        // Length and the indexer: the emitter reads the sequence header and the character inline (the indexer
        // with a bounds check) and does not call the named runtime functions.
        if (instance && name == "get_Length" && Args() && signature.ReturnType == intType)
            return new("ha_sequence_length", [stringType], intType, true);
        if (instance && name == "get_Chars" && Args(intType) && signature.ReturnType == CliType.Char)
            return new("ha_string_char", [stringType, intType], CliType.Char, true);
        // Substring(start): the emitter computes the missing length as Length - start.
        if (instance && name == "Substring" && Args(intType) && signature.ReturnType == stringType)
            return new("ha_string_substring", [stringType, intType], stringType, true, Special: "substring1");
        if (instance && name == "Substring" && Args(intType, intType) && signature.ReturnType == stringType)
            return new("ha_string_substring", [stringType, intType, intType], stringType, true);
        var chars = new CliType(TypeKind.Array, Element: CliType.Char);
        // ToCharArray(): the emitter passes start 0 and the whole length.
        if (instance && name == "ToCharArray" && Args() && signature.ReturnType == chars)
            return new("ha_string_to_array", [stringType], chars, true, Special: "tochars0");
        if (instance && name == "ToCharArray" && Args(intType, intType) && signature.ReturnType == chars)
            return new("ha_string_to_array", [stringType, intType, intType], chars, true);
        // Concat of two, three or four strings: one runtime function per count.
        if (
            !instance
            && name == "Concat"
            && parameterTypes.Length is >= 2 and <= 4
            && parameterTypes.All(parameterType => parameterType == stringType)
            && signature.ReturnType == stringType
        )
            return new("ha_string_concat" + parameterTypes.Length, parameterTypes, stringType);
        // Concat(string[]), which the C# compiler uses for five or more operands (StringArrayConcat.cs).
        if (
            !instance
            && name == "Concat"
            && Args(new CliType(TypeKind.Array, Element: stringType))
            && signature.ReturnType == stringType
        )
            return new(StringArrayConcatRuntime(), parameterTypes, stringType);
        if (!instance && name == "IsNullOrEmpty" && Args(stringType) && signature.ReturnType == CliType.Boolean)
            return new("ha_string_is_null_or_empty", parameterTypes, CliType.Boolean);
        // ==, != and the static Equals compare the characters; "invert" makes the emitter negate the result.
        if (
            !instance
            && name is "op_Equality" or "op_Inequality" or "Equals"
            && Args(stringType, stringType)
            && signature.ReturnType == CliType.Boolean
        )
            return new(
                "ha_string_equals",
                parameterTypes,
                CliType.Boolean,
                Special: name == "op_Inequality" ? "invert" : ""
            );
        if (instance && name == "Equals" && Args(stringType) && signature.ReturnType == CliType.Boolean)
            return new("ha_string_equals", [stringType, stringType], CliType.Boolean, true);
        // Equals(object): the argument may be anything, so the call goes to the generated object equality
        // function (ObjectEquality.cs), which the flag below requests.
        if (instance && name == "Equals" && Args(CliType.Object) && signature.ReturnType == CliType.Boolean)
        {
            needsObjectEquality = true;
            return new(
                "ha_object_equals_instance",
                [stringType, CliType.Object],
                CliType.Boolean,
                true,
                Special: "object_equality"
            );
        }
        // Constructors: new string(char, count), new string(char[]) and new string(char[], start, length).
        // A string constructor allocates the string itself, so the runtime function returns the new object.
        if (instance && name == ".ctor" && signature.ReturnType == CliType.Void && Args(CliType.Char, intType))
            return new("ha_string_repeat", parameterTypes, stringType, Constructor: true);
        if (instance && name == ".ctor" && signature.ReturnType == CliType.Void && Args(chars))
            return new("ha_string_from_array", parameterTypes, stringType, Constructor: true);
        if (instance && name == ".ctor" && signature.ReturnType == CliType.Void && Args(chars, intType, intType))
            return new("ha_string_from_chars", parameterTypes, stringType, Constructor: true);
        return null;
    }

    /// <summary>
    /// Returns the element type of the array an element instruction operates on. Fails when the value on the
    /// stack is not known to be an array of a specific element type (for example System.Array or null).
    /// </summary>
    internal static CliType ArrayElement(CliType array, Instruction instruction)
    {
        if (array.Kind != TypeKind.Array || array.Element == null)
            throw new CompilationException($"Typed array required at IL_{instruction.Offset:x4}");
        return array.Element;
    }

    /// <summary>
    /// True when the ldelem/stelem variant named <paramref name="name"/> may be applied to an array with this
    /// element type. An enum element is treated as its underlying integer type.
    /// </summary>
    internal static bool ElementOpcodeMatches(string name, CliType element) =>
        ElementStorageOpcodeMatches(name, element.IsEnum ? new CliType(element.Kind) : element);

    /// <summary>
    /// The opcode table behind <see cref="ElementOpcodeMatches"/>. The sign-extending loads ldelem.i1 and
    /// ldelem.i2 are accepted for SByte and Int16 only. The zero-extending loads ldelem.u1 and ldelem.u2 and the
    /// stores stelem.i1 and stelem.i2 (IL has no unsigned store variants) are accepted for every element of
    /// that size. The 32-bit forms are accepted for Int32 and UInt32 alike.
    /// </summary>
    private static bool ElementStorageOpcodeMatches(string name, CliType element) =>
        name switch
        {
            "ldelem.i" or "stelem.i" => element.IsNativeInteger,
            "ldelem.i8" => element.Kind is TypeKind.Int64 or TypeKind.UInt64,
            "stelem.i8" => element.Kind is TypeKind.Int64 or TypeKind.UInt64,
            "ldelem.r4" or "stelem.r4" => element == CliType.Single,
            "ldelem.r8" or "stelem.r8" => element == CliType.Double,
            "ldelem.i1" => element == CliType.SByte,
            "ldelem.i2" => element == CliType.Int16,
            "ldelem.i4" or "ldelem.u4" or "stelem.i4" => element == CliType.Int32 || element == CliType.UInt32,
            "ldelem.u1" or "stelem.i1" => element == CliType.Byte
                || element == CliType.SByte
                || element == CliType.Boolean,
            "ldelem.u2" or "stelem.i2" => element == CliType.Char
                || element == CliType.UInt16
                || element == CliType.Int16,
            "ldelem.ref" or "stelem.ref" => element.IsReference,
            // The forms with a type token; the verifier compares the token with the element type separately.
            "ldelem" or "stelem" => true,
            _ => false,
        };

    /// <summary>
    /// The alignment in bytes of a value of this type inside an array: the pointer size for a reference, the
    /// largest field alignment for a struct (1 when it has no fields), the element size for a primitive.
    /// </summary>
    private int StorageAlignment(CliType type) =>
        type.IsReference ? pointerBits / 8
        : type.Kind == TypeKind.ValueType
            ? Layout(type).Fields.Select(field => StorageAlignment(field.Type)).DefaultIfEmpty(1).Max()
        : ElementBytes(type);

    /// <summary>
    /// The number of bytes between the start of an array object and its first element: the sequence header
    /// (the descriptor pointer and two 32-bit fields, length and flags) rounded up to the element alignment.
    /// </summary>
    private int ArrayHeaderBytes(CliType element)
    {
        int alignment = StorageAlignment(element),
            header = pointerBits / 8 + 8;
        return (header + alignment - 1) / alignment * alignment;
    }

    /// <summary>
    /// The number of bytes a primitive or reference element occupies in an array. On the evaluation stack the
    /// small integer types are 32 bits wide (<see cref="CliType.Bits"/> says 32); in an array they are stored
    /// in one or two bytes. Not meaningful for a struct, whose size comes from <see cref="ElementSize"/>.
    /// </summary>
    private int ElementBytes(CliType type)
    {
        if (type.IsReference)
            return pointerBits / 8;
        return type.Kind switch
        {
            TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean => 1,
            TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16 => 2,
            _ => type.Bits / 8,
        };
    }

    /// <summary>
    /// The LLVM type used to load or store one element: the struct type, float or double, <c>ptr</c>, or an
    /// integer of exactly the stored width.
    /// </summary>
    private string ElementStorage(CliType type) =>
        type.Kind == TypeKind.ValueType || type.IsFloat ? type.Llvm
        : type.IsReference ? "ptr"
        : "i" + (ElementBytes(type) * 8);

    /// <summary>
    /// The element size as an LLVM constant expression of type i32. The size of a struct is left to LLVM, which
    /// knows the target's data layout: the address of element 1 of a struct array that starts at null.
    /// </summary>
    private string ElementSize(CliType type) =>
        type.Kind == TypeKind.ValueType
            ? $"ptrtoint (ptr getelementptr ({type.Llvm}, ptr null, i32 1) to i32)"
            : ElementBytes(type).ToString();

    /// <summary>
    /// Emits the module-level definitions for sequences: the header type, the declarations of the runtime
    /// functions for arrays and strings, the type descriptor of every array type in <see cref="arrays"/>, the
    /// characters of every string in <see cref="literals"/> and the bytes of every blob in <see cref="blobs"/>.
    /// </summary>
    private void EmitSequenceGlobals(StringBuilder output)
    {
        // The start of every array and string (HaSequence): type descriptor, length, flags.
        output.AppendLine("%ha_sequence = type { ptr, i32, i32 }");
        // In every runtime function the first ptr parameter is the context.
        output.AppendLine(
            "declare ptr @ha_array_new(ptr, ptr, i32)\ndeclare ptr @ha_array_at(ptr, ptr, i32, i32, i32)\ndeclare i32 @ha_sequence_length(ptr, ptr)"
        );
        output.AppendLine(
            "declare i32 @ha_array_initialize(ptr, ptr, ptr, i32)\ndeclare void @ha_array_copy(ptr, ptr, i32, ptr, i32, i32)"
        );
        output.AppendLine(
            "declare ptr @ha_int64_string(ptr, i64)\ndeclare ptr @ha_uint64_string(ptr, i64)\ndeclare ptr @ha_int32_string(ptr, i32)\ndeclare ptr @ha_string_literal(ptr, ptr, i32)\ndeclare ptr @ha_string_repeat(ptr, i32, i32)\ndeclare ptr @ha_string_from_array(ptr, ptr)"
        );
        output.AppendLine(
            "declare ptr @ha_string_from_chars(ptr, ptr, i32, i32)\ndeclare ptr @ha_string_to_array(ptr, ptr, i32, i32)"
        );
        output.AppendLine(
            "declare ptr @ha_string_concat2(ptr, ptr, ptr)\ndeclare ptr @ha_string_concat3(ptr, ptr, ptr, ptr)\ndeclare ptr @ha_string_concat4(ptr, ptr, ptr, ptr, ptr)"
        );
        output.AppendLine(
            "declare ptr @ha_string_substring(ptr, ptr, i32, i32)\ndeclare i32 @ha_string_char(ptr, ptr, i32)\ndeclare i32 @ha_string_equals(ptr, ptr, ptr)\ndeclare i32 @ha_string_is_null_or_empty(ptr, ptr)"
        );
        // One type descriptor (%ha_type_info, HaType in the runtime header) per array type.
        foreach (var pair in arrays)
        {
            var element = pair.Key.Element!;
            // For an array of structs, where the references lie inside one element: each entry is the chain of
            // field indices that leads to one reference field, through nested structs.
            var referencePaths = element.Kind == TypeKind.ValueType ? ReferencePaths(Layout(element)).ToArray() : [];
            // The collector needs byte offsets: a table of them, each computed by LLVM as the address of that
            // field in an element placed at null.
            if (referencePaths.Length != 0)
                output.AppendLine(
                    $"@{pair.Value}_refs = private constant [{referencePaths.Length} x i32] [{string.Join(", ", referencePaths.Select(path => $"i32 ptrtoint (ptr getelementptr ({element.Llvm}, ptr null, i32 0, {string.Join(", ", path.Select(fieldIndex => "i32 " + fieldIndex))}) to i32)"))}]"
                );
            // Descriptor fields in order: ABI version 5 (HA_RUNTIME_ABI); header size; number of reference
            // offsets and the table of them; kind (5 = HA_TYPE_STRUCT_ARRAY, 2 = HA_TYPE_REFERENCE_ARRAY,
            // 1 = HA_TYPE_VALUE_ARRAY); element size; base type, which an array descriptor does not have.
            output.AppendLine(
                $"@{pair.Value} = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 {ArrayHeaderBytes(element)}, i32 {referencePaths.Length}, ptr {(referencePaths.Length == 0 ? "null" : "@" + pair.Value + "_refs")}, i32 {(element.Kind == TypeKind.ValueType ? 5 : element.IsReference ? 2 : 1)}, i32 {ElementSize(element)}, ptr null }}"
            );
        }
        // String data as arrays of UTF-16 code units, without a terminator: the length is passed separately
        // wherever a literal is used. The empty string is emitted as an array of one zero unit.
        foreach (var pair in literals)
            output.AppendLine(
                pair.Key.Length == 0
                    ? $"@{pair.Value} = private constant [1 x i16] zeroinitializer"
                    : $"@{pair.Value} = private constant [{pair.Key.Length} x i16] [{string.Join(", ", pair.Key.Select(character => $"i16 {(int)character}"))}]"
            );
        // Array initializer data, byte for byte as stored in the assembly.
        foreach (var blob in blobs.Values)
            output.AppendLine(
                $"@{blob.Symbol} = private constant [{blob.Bytes.Length} x i8] [{string.Join(", ", blob.Bytes.Select(dataByte => $"i8 {dataByte}"))}]"
            );
    }
}
