// The generic static methods of System.Array: Empty, Sort, BinarySearch, Find, FindLast, FindAll, FindIndex,
// FindLastIndex, Exists, TrueForAll, ForEach and ConvertAll.
//
// These are implemented in C# by generic static helper classes in the namespace NilFramework.CompilerServices:
// ArrayAlgorithms<T>, ArrayPairAlgorithms<TKey, TValue> and ArrayMapping<TInput, TOutput> (framework/collections)
// and ArrayEmpty<T>. A call of Array.Sort<int>(...) becomes a call of ArrayAlgorithms<int>.Sort(...): the type
// arguments of the generic method become the type arguments of the helper class. ResolveMethod (Generics.cs)
// asks this file before it tries the general resolution.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// If the instruction calls one of the supported generic methods of System.Array, returns the helper
    /// method to call instead, instantiated for the call's type arguments. Returns null for any other call.
    /// Fails when the method is one of the supported names but no helper overload has its signature.
    /// </summary>
    /// <param name="caller">The method that contains the call; its generic context resolves type arguments
    /// that are themselves generic parameters.</param>
    private MethodModel? ResolveArrayAlgorithm(Instruction instruction, MethodModel caller)
    {
        // A call of a generic method with type arguments is named by a method specification: the method
        // (here a member reference into the reference library) plus the argument list.
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MethodSpecification)
            return null;
        var methodSpecification = metadata.GetMethodSpecification((MethodSpecificationHandle)token);
        if (methodSpecification.Method.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)methodSpecification.Method);
        if (member.Parent.Kind != HandleKind.TypeReference)
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        string name = metadata.GetString(member.Name);
        if (
            metadata.GetString(owner.Namespace) != "System"
            || metadata.GetString(owner.Name) != "Array"
            || name
                is not (
                    "Empty"
                    or "Sort"
                    or "BinarySearch"
                    or "Find"
                    or "FindLast"
                    or "FindAll"
                    or "FindIndex"
                    or "FindLastIndex"
                    or "Exists"
                    or "TrueForAll"
                    or "ForEach"
                    or "ConvertAll"
                )
        )
            return null;
        // For example [int] for Array.Sort<int>.
        var typeArguments = methodSpecification.DecodeSignature(signatures, caller.Generic).ToArray();
        // The helper class is chosen by the method and by the number of its generic arguments.
        string helperName = (name, typeArguments.Length) switch
        {
            ("Empty", 1) => "ArrayEmpty`1",
            (_, 1) => "ArrayAlgorithms`1",
            ("Sort", 2) => "ArrayPairAlgorithms`2",
            ("ConvertAll", 2) => "ArrayMapping`2",
            _ => throw new CompilationException("Unsupported Array generic arity"),
        };
        // The signature of the called Array method with its generic method parameters replaced by the type
        // arguments (they are method arguments there, hence the second list of the GenericContext).
        var requested = member.DecodeMethodSignature(signatures, new GenericContext([], typeArguments));
        var helper = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices." + helperName
        );
        if (helper.IsNil)
            throw new CompilationException("Array algorithms require the collections profile");
        // In the helper the same types are arguments of the class (the first list). Pick the static helper
        // method with the requested name whose signature, decoded in that context, has the same parameter
        // and return types as the call; this selects among the overloads of Sort, BinarySearch and the others.
        var context = new GenericContext(typeArguments, []);
        foreach (var methodHandle in metadata.GetTypeDefinition(helper).GetMethods())
        {
            var definition = metadata.GetMethodDefinition(methodHandle);
            if (metadata.GetString(definition.Name) != name)
                continue;
            var signature = definition.DecodeSignature(signatures, context);
            if (
                !signature.Header.IsInstance
                && signature.ReturnType == requested.ReturnType
                && signature.ParameterTypes.SequenceEqual(requested.ParameterTypes)
            )
                return Discover(methodHandle, context: context);
        }
        throw new CompilationException("Unsupported Array algorithm overload: " + name);
    }
}
