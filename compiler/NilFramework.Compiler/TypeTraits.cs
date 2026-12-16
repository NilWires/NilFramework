// The compile-time intrinsic NilFramework.CompilerServices.TypeTraits.Implements<T, TInterface>().
//
// Library code calls it to ask whether a type argument implements an interface. Because every generic method is
// compiled separately for each set of type arguments, the answer is known while compiling: the call is replaced
// by the constant 1 or 0 and no runtime type test is emitted. Called from the intrinsic lookup in Sequences.cs;
// the emitter (LlvmEmitter.cs) turns the two Special markers into the constant.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Recognizes a call to TypeTraits.Implements&lt;T, TInterface&gt;() and evaluates it.
    /// </summary>
    /// <param name="instruction">A call-like instruction in <see cref="activeMethod"/>.</param>
    /// <returns>
    /// Null when the instruction is not this intrinsic. Otherwise an intrinsic with no runtime function and no
    /// arguments whose Special is "type_implements_true" or "type_implements_false".
    /// </returns>
    /// <exception cref="CompilationException">The call or the declaration does not have the required shape.</exception>
    private RuntimeIntrinsic? TypeTraitIntrinsic(Instruction instruction)
    {
        // A call to a generic method with type arguments is encoded as a MethodSpec that wraps the method.
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MethodSpecification)
            return null;
        var specification = metadata.GetMethodSpecification((MethodSpecificationHandle)token);
        if (specification.Method.Kind != HandleKind.MethodDefinition)
            return null;
        var method = metadata.GetMethodDefinition((MethodDefinitionHandle)specification.Method);
        if (
            FullName((MethodDefinitionHandle)specification.Method)
            != "NilFramework.CompilerServices.TypeTraits.Implements"
        )
            return null;
        // The two type arguments of the call, with the generic parameters of the calling method already
        // replaced by its concrete types.
        var arguments = specification.DecodeSignature(signatures, activeMethod?.Generic).ToArray();
        var signature = method.DecodeSignature(signatures, new GenericContext([], arguments));
        // The method is identified by name only, so its shape is checked here: a plain call of a static,
        // parameterless method with two type parameters that returns bool.
        if (
            instruction.Op != System.Reflection.Emit.OpCodes.Call
            || arguments.Length != 2
            || method.GetGenericParameters().Count != 2
            || (method.Attributes & MethodAttributes.Static) == 0
            || signature.ReturnType != CliType.Boolean
            || signature.ParameterTypes.Length != 0
        )
            throw new CompilationException(
                "TypeTraits.Implements requires the static bool Implements<T,TInterface>() intrinsic signature"
            );
        // TInterface must be an interface defined in the compiled assembly.
        var requested = arguments[1];
        if (requested.Definition.IsNil || !IsInterface(requested.Definition))
            throw new CompilationException(
                "TypeTraits.Implements requires a local interface as its second type argument"
            );
        // The answer is the assignability test for T. A struct is tested in its boxed form, because only a
        // box of the struct is assignable to an interface.
        var actual = arguments[0];
        bool implements = Accepts(
            requested,
            actual.Kind == TypeKind.ValueType ? new CliType(TypeKind.Boxed, Element: actual) : actual
        );
        return new("", [], CliType.Boolean, Special: implements ? "type_implements_true" : "type_implements_false");
    }
}
