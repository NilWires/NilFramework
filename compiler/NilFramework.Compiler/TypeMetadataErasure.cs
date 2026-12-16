// Detection of erased built-in types inside type tokens used for runtime type metadata.
//
// The signature provider maps the referenced types System.Delegate and System.EventArgs to plain Object
// (Signatures.GetTypeFromReference), so after decoding, List<Delegate> and List<object> are the same CliType.
// Code generation works on that erased form. The runtime type metadata (RuntimeTypeMetadata.cs), however, gives
// each type an identity, and an erased type has none of its own. The check here inspects the raw signature of a
// type token, before that mapping, and rejects a type specification that mentions an erased type inside it.
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Whether the compiled assembly defines System.EventArgs itself. In that case references to it resolve to
    /// that definition and the type is not erased.
    /// </summary>
    private bool HasOwnedEventArgs() =>
        metadata.TypeDefinitions.Any(typeHandle => TypeName(typeHandle) == "System.EventArgs");

    /// <summary>
    /// A signature decoder whose result type is bool instead of a type: each callback answers "does this part of
    /// the signature mention an erased built-in type?". Leaves answer for themselves and composite types combine
    /// the answers of their parts with OR.
    /// </summary>
    private sealed class ErasedAliasScanner : ISignatureTypeProvider<bool, object?>
    {
        /// <summary>Primitive types are never erased.</summary>
        public bool GetPrimitiveType(PrimitiveTypeCode code) => false;

        /// <summary>Types defined in the assembly keep their identity.</summary>
        public bool GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte kind) => false;

        /// <summary>
        /// The leaf that can answer true: a reference to System.Delegate, or to System.EventArgs when the
        /// assembly has no definition of System.EventArgs of its own.
        /// </summary>
        public bool GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte kind)
        {
            var type = reader.GetTypeReference(handle);
            return reader.GetString(type.Namespace) == "System"
                && (
                    reader.GetString(type.Name) == "Delegate"
                    || reader.GetString(type.Name) == "EventArgs"
                        // Same test as HasOwnedEventArgs, written against the reader because this nested
                        // class has no access to the compiler instance.
                        && !reader.TypeDefinitions.Any(definitionHandle =>
                        {
                            var own = reader.GetTypeDefinition(definitionHandle);
                            return reader.GetString(own.Namespace) == "System"
                                && reader.GetString(own.Name) == "EventArgs";
                        })
                );
        }

        /// <summary>A nested type specification is scanned recursively.</summary>
        public bool GetTypeFromSpecification(
            MetadataReader reader,
            object? context,
            TypeSpecificationHandle handle,
            byte kind
        ) => reader.GetTypeSpecification(handle).DecodeSignature(this, context);

        /// <summary>A generic instantiation mentions an erased type if the generic type or any argument does.</summary>
        public bool GetGenericInstantiation(bool type, ImmutableArray<bool> args) => type || args.Any(value => value);

        /// <summary>Generic parameters are not erased types.</summary>
        public bool GetGenericMethodParameter(object? context, int index) => false;

        /// <summary>Generic parameters are not erased types.</summary>
        public bool GetGenericTypeParameter(object? context, int index) => false;

        /// <summary>Arrays, pointers and pinned types pass on the answer of their element type.</summary>
        public bool GetArrayType(bool element, ArrayShape shape) => element;

        /// <inheritdoc cref="GetArrayType"/>
        public bool GetSZArrayType(bool element) => element;

        /// <inheritdoc cref="GetArrayType"/>
        public bool GetByReferenceType(bool element) => element;

        /// <inheritdoc cref="GetArrayType"/>
        public bool GetPointerType(bool element) => element;

        /// <inheritdoc cref="GetArrayType"/>
        public bool GetPinnedType(bool element) => element;

        /// <summary>A modified type mentions an erased type if the modifier or the modified type does.</summary>
        public bool GetModifiedType(bool modifier, bool element, bool required) => modifier || element;

        /// <summary>A function pointer mentions an erased type if its return type or any parameter does.</summary>
        public bool GetFunctionPointerType(MethodSignature<bool> signature) =>
            signature.ReturnType || signature.ParameterTypes.Any(value => value);
    }

    /// <summary>
    /// Rejects a type token that is a type specification (a generic instantiation, array and so on) containing
    /// an erased built-in type. Called for instructions whose type token becomes runtime type metadata. A token
    /// that is itself a reference to an erased type is not a type specification and is rejected by the caller.
    /// </summary>
    /// <param name="instruction">An instruction whose operand is a type token.</param>
    private void ValidateTypeTokenOrigin(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (
            token.Kind == HandleKind.TypeSpecification
            && metadata
                .GetTypeSpecification((TypeSpecificationHandle)token)
                .DecodeSignature(new ErasedAliasScanner(), null)
        )
            throw new CompilationException("Erased builtin type arguments have no bounded metadata identity");
    }
}
