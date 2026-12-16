// Weak reference intrinsics: the static methods Bind and Read of NilFramework.CompilerServices.WeakMetadata.
//
// The framework's WeakReference class (framework/collections/WeakReference.cs) does not store its target in a
// field, which the garbage collector would treat as a strong reference. It calls WeakMetadata.Bind(owner,
// target) to associate a target with the WeakReference object and WeakMetadata.Read(owner) to get the target
// back, or null. The compiler replaces the two calls with calls of the external functions hex_weak_bind and
// hex_weak_read, which the emitter declares when weakReferencesEnabled is set.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Set when the program uses a weak reference intrinsic. The emitter then declares the two support
    /// functions, and the debug map records the fact.
    /// </summary>
    private bool weakReferencesEnabled;

    /// <summary>
    /// Recognises a call of WeakMetadata.Bind(object, object) or WeakMetadata.Read(object), with WeakMetadata
    /// defined in the compiled assembly, and returns the function that replaces it; returns null for any
    /// other callee.
    /// </summary>
    private RuntimeIntrinsic? WeakReferenceIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MethodDefinition)
            return null;
        var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        if (TypeName(method.GetDeclaringType()) != "NilFramework.CompilerServices.WeakMetadata")
            return null;
        var signature = method.DecodeSignature(signatures, null);
        var name = metadata.GetString(method.Name);
        // Other methods of the class are compiled normally.
        bool isBind = name == "Bind";
        if (!isBind && name != "Read")
            return null;
        // The expected shapes are static void Bind(object, object) and static object Read(object).
        if (
            signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != (isBind ? CliType.Void : CliType.Object)
            || !signature.ParameterTypes.SequenceEqual(
                isBind ? new[] { CliType.Object, CliType.Object } : new[] { CliType.Object }
            )
        )
            throw new CompilationException("Invalid weak reference intrinsic contract");
        weakReferencesEnabled = true;
        // Read may return null (no target, or the target was collected), hence NullableResult.
        return new(
            isBind ? "hex_weak_bind" : "hex_weak_read",
            signature.ParameterTypes.ToArray(),
            signature.ReturnType,
            NullableResult: !isBind
        );
    }
}
