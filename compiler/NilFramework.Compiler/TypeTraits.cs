using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private RuntimeIntrinsic? TypeTraitIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MethodSpecification) return null;
        var specification = metadata.GetMethodSpecification((MethodSpecificationHandle)token);
        if (specification.Method.Kind != HandleKind.MethodDefinition) return null;
        var method = metadata.GetMethodDefinition((MethodDefinitionHandle)specification.Method);
        if (FullName((MethodDefinitionHandle)specification.Method) != "NilFramework.CompilerServices.TypeTraits.Implements") return null;
        var arguments = specification.DecodeSignature(signatures, activeMethod?.Generic).ToArray();
        var signature = method.DecodeSignature(signatures, new GenericContext([], arguments));
        if (instruction.Op != System.Reflection.Emit.OpCodes.Call || arguments.Length != 2 || method.GetGenericParameters().Count != 2 ||
            (method.Attributes & MethodAttributes.Static) == 0 || signature.ReturnType != CliType.Boolean || signature.ParameterTypes.Length != 0)
            throw new CompilationException("TypeTraits.Implements requires the static bool Implements<T,TInterface>() intrinsic signature");
        var requested = arguments[1];
        if (requested.Definition.IsNil || !IsInterface(requested.Definition))
            throw new CompilationException("TypeTraits.Implements requires a local interface as its second type argument");
        var actual = arguments[0];
        bool implements = Accepts(requested, actual.Kind == TypeKind.ValueType ? new CliType(TypeKind.Boxed, Element:actual) : actual);
        return new("", [], CliType.Boolean, Special:implements ? "type_implements_true" : "type_implements_false");
    }
}
