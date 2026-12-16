// Calls to System.IDisposable.Dispose.
//
// System.IDisposable is not defined in the compiled assembly, so a call to its Dispose method has no method
// definition to bind to. The compiler handles the two shapes of the call separately:
//   - "constrained. T" followed by "callvirt IDisposable::Dispose" with T a struct of the assembly (what the C#
//     compiler emits for using/foreach over a struct): the call is bound at compile time to the struct's own
//     Dispose method (ConstrainedDisposalReceiver, ConcreteDisposer);
//   - a plain "callvirt IDisposable::Dispose" on an object reference: the call goes to one generated function,
//     ha_dispose_dispatch, that compares the run-time type of the object with every concrete type that
//     implements IDisposable and calls that type's Dispose (DisposalIntrinsic, DiscoverDisposers, EmitDisposers).
// Which method implements Dispose for a type is answered either by the compiler's own metadata lookup ("legacy")
// or by the second resolver (ResolverBridge.cs), depending on the resolver mode; see MethodResolverMode.
using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    // Roslyn foreach/using over a concrete struct calls IDisposable through a
    // constrained byref. Resolve it directly: boxing would lose mutations and
    // allocate on an otherwise allocation-free enumerator cleanup path.
    /// <summary>
    /// Recognises a constrained call of IDisposable.Dispose on a struct and returns the struct type.
    /// </summary>
    /// <param name="caller">The method that contains the call; null yields null.</param>
    /// <param name="call">The call instruction.</param>
    /// <returns>
    /// The struct type named by the <c>constrained.</c> prefix, or null when the instruction is not such a
    /// call. Throws when the prefix names anything but a struct of the assembly that implements IDisposable.
    /// </returns>
    private CliType? ConstrainedDisposalReceiver(MethodModel? caller, Instruction call)
    {
        if (caller == null)
            return null;
        // The instruction just before the call must be the constrained. prefix.
        int index = caller.Instructions.FindIndex(instruction => instruction.Offset == call.Offset);
        if (index < 1 || caller.Instructions[index - 1].Op != System.Reflection.Emit.OpCodes.Constrained)
            return null;
        // The call must name System.IDisposable.Dispose by member reference.
        var token = System.Reflection.Metadata.Ecma335.MetadataTokens.EntityHandle(call.Operand);
        if (
            token.Kind != HandleKind.MemberReference
            || !IsDisposalMember(metadata.GetMemberReference((MemberReferenceHandle)token))
        )
            return null;
        var constrainedType = TokenType(caller.Instructions[index - 1]);
        if (
            constrainedType.Kind != TypeKind.ValueType
            || constrainedType.Definition.IsNil
            || !ImplementsDisposable(constrainedType)
        )
            throw new CompilationException("constrained IDisposable requires a local struct implementation");
        return constrainedType;
    }

    /// <summary>
    /// Returns the method that implements IDisposable.Dispose for a struct type, discovering it for
    /// compilation. Precondition: <paramref name="type"/> is a struct of the assembly that implements
    /// IDisposable.
    /// </summary>
    private MethodModel ConcreteDisposer(CliType type)
    {
        // In DotNet mode the second resolver decides alone.
        if (resolverMode == MethodResolverMode.DotNet)
            return ResolverDisposer(type)!;
        // Otherwise the compiler's own lookup decides. legacyDispatchBindings counts such decisions for the
        // resolver report in the debug map. When a second resolver is present (Shadow mode) its answer is
        // compared with the legacy one and a difference fails the compilation.
        legacyDispatchBindings++;
        var legacy = ConcreteDisposerLegacy(type);
        if (bindingResolver != null)
        {
            var candidate = ResolverDisposer(type)!;
            CompareResolution(
                "dispose",
                ExportBindingType(type),
                Binding(legacy.Handle, legacy.Generic),
                Binding(candidate.Handle, candidate.Generic)
            );
        }
        return legacy;
    }

    /// <summary>
    /// The compiler's own lookup of a struct's Dispose implementation in the metadata of the struct: an
    /// explicit interface implementation wins; otherwise the struct must declare exactly one public instance
    /// <c>void Dispose()</c>.
    /// </summary>
    private MethodModel ConcreteDisposerLegacy(CliType type)
    {
        var definition = metadata.GetTypeDefinition(type.Definition);
        // The bodies of the MethodImpl rows of the struct whose declaration is
        // System.IDisposable.Dispose, that is, the methods written as "void IDisposable.Dispose()".
        var explicitBodies = definition
            .GetMethodImplementations()
            .Select(metadata.GetMethodImplementation)
            .Where(implementation =>
                implementation.MethodDeclaration.Kind == HandleKind.MemberReference
                && IsDisposalMember(
                    metadata.GetMemberReference((MemberReferenceHandle)implementation.MethodDeclaration)
                )
            )
            .Select(implementation => implementation.MethodBody)
            .ToArray();
        if (explicitBodies.Length != 0)
        {
            if (explicitBodies.Length != 1 || explicitBodies[0].Kind != HandleKind.MethodDefinition)
                throw new CompilationException(
                    "constrained IDisposable has an invalid explicit implementation mapping"
                );
            return Discover((MethodDefinitionHandle)explicitBodies[0], context: TypeContext(type));
        }
        // The implicit implementations: public, non-static methods named Dispose that take no
        // parameters and return void.
        var candidates = definition
            .GetMethods()
            .Where(methodHandle =>
            {
                var method = metadata.GetMethodDefinition(methodHandle);
                if (
                    metadata.GetString(method.Name) != "Dispose"
                    || (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                    || (method.Attributes & System.Reflection.MethodAttributes.MemberAccessMask)
                        != System.Reflection.MethodAttributes.Public
                )
                    return false;
                var signature = method.DecodeSignature(signatures, TypeContext(type));
                return signature.ReturnType == CliType.Void && signature.ParameterTypes.Length == 0;
            })
            .ToArray();
        if (candidates.Length != 1)
            throw new CompilationException("constrained IDisposable must resolve to one local Dispose implementation");
        return Discover(candidates[0], context: TypeContext(type));
    }

    /// <summary>
    /// Set when the program contains a non-constrained call of IDisposable.Dispose, which requires the
    /// ha_dispose_dispatch function.
    /// </summary>
    private bool needsDispose;

    /// <summary>
    /// The cases of ha_dispose_dispatch: each concrete object type that implements IDisposable (a class or the
    /// box of a struct) with the Dispose method to call for it.
    /// </summary>
    private readonly List<(CliType Type, MethodModel Method)> disposers = [];

    /// <summary>
    /// Tells whether a type implements System.IDisposable, directly, through another interface it implements
    /// or through a base class.
    /// </summary>
    private bool ImplementsDisposable(CliType type)
    {
        // Of the types without a definition in the assembly, only the IDisposable type itself qualifies.
        if (type.Definition.IsNil)
            return type == CliType.Disposable;
        foreach (var implementationHandle in metadata.GetTypeDefinition(type.Definition).GetInterfaceImplementations())
        {
            var implemented = metadata.GetInterfaceImplementation(implementationHandle).Interface;
            // The interface is System.IDisposable itself, referenced from another assembly.
            if (implemented.Kind == HandleKind.TypeReference)
            {
                var reference = metadata.GetTypeReference((TypeReferenceHandle)implemented);
                if (
                    metadata.GetString(reference.Namespace) == "System"
                    && metadata.GetString(reference.Name) == "IDisposable"
                )
                    return true;
            }
            // The interface is defined in the assembly and itself extends IDisposable.
            if (
                implemented.Kind == HandleKind.TypeDefinition
                && ImplementsDisposable(DefinedType((TypeDefinitionHandle)implemented))
            )
                return true;
            // The interface is a generic instantiation (a type specification); decode it with the generic
            // arguments of the type and test the result the same way.
            if (
                implemented.Kind == HandleKind.TypeSpecification
                && ImplementsDisposable(
                    metadata
                        .GetTypeSpecification((TypeSpecificationHandle)implemented)
                        .DecodeSignature(signatures, TypeContext(type))
                )
            )
                return true;
        }
        return Parent(type) is { } parent && ImplementsDisposable(parent);
    }

    /// <summary>
    /// Tells whether a member reference denotes <c>void System.IDisposable.Dispose()</c>, the instance method.
    /// </summary>
    private bool IsDisposalMember(MemberReference member)
    {
        if (member.Parent.Kind != HandleKind.TypeReference)
            return false;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (
            metadata.GetString(owner.Namespace) != "System"
            || metadata.GetString(owner.Name) != "IDisposable"
            || metadata.GetString(member.Name) != "Dispose"
        )
            return false;
        var signature = member.DecodeMethodSignature(signatures, null);
        return signature.Header.IsInstance
            && signature.ReturnType == CliType.Void
            && signature.ParameterTypes.Length == 0;
    }

    /// <summary>
    /// Maps a call of IDisposable.Dispose on an object reference to the generated dispatcher
    /// ha_dispose_dispatch(ctx, object); returns null for any other member. The intrinsic lookup in
    /// Sequences.cs tries the constrained struct case before it reaches this method.
    /// </summary>
    private RuntimeIntrinsic? DisposalIntrinsic(MemberReference member)
    {
        if (!IsDisposalMember(member))
            return null;
        needsDispose = true;
        return new("ha_dispose_dispatch", [CliType.Disposable], CliType.Void, Receiver: true);
    }

    /// <summary>
    /// Finds the Dispose implementation of every concrete object type that implements IDisposable and adds the
    /// pairs to <see cref="disposers"/>. Called from the dispatch discovery in TypeSystem.cs, repeatedly, as
    /// more types become known.
    /// </summary>
    /// <returns>True when the call discovered methods that were not known before.</returns>
    private bool DiscoverDisposers()
    {
        if (!needsDispose)
            return false;
        int methodCountBefore = methods.Count;
        // ReferenceCandidates yields the types an object can have at run time: the non-abstract classes, the
        // boxes of boxed value types and the array types. For a box the test applies to the value type in it.
        foreach (
            var actual in ReferenceCandidates()
                .ToArray()
                .Where(candidateType =>
                    ImplementsDisposable(candidateType.Kind == TypeKind.Boxed ? candidateType.Element! : candidateType)
                )
        )
        {
            if (disposers.Any(disposer => disposer.Type == actual))
                continue;
            // In DotNet mode the second resolver names the implementation.
            if (resolverMode == MethodResolverMode.DotNet)
            {
                disposers.Add((actual, ResolverDisposer(actual.Kind == TypeKind.Boxed ? actual.Element! : actual)!));
                continue;
            }
            // Legacy lookup: walk from the type up its base classes and take the first class that declares
            // exactly one parameterless void method named "Dispose" or "System.IDisposable.Dispose" (the
            // metadata name of an explicit interface implementation).
            for (
                var type = actual.Kind == TypeKind.Boxed ? actual.Element! : actual;
                type != null && !type.Definition.IsNil;
                type = Parent(type)
            )
            {
                var candidates = metadata
                    .GetTypeDefinition(type.Definition)
                    .GetMethods()
                    .Where(methodHandle =>
                    {
                        var method = metadata.GetMethodDefinition(methodHandle);
                        string name = metadata.GetString(method.Name);
                        if (name is not ("Dispose" or "System.IDisposable.Dispose"))
                            return false;
                        var signature = method.DecodeSignature(signatures, TypeContext(type));
                        return name is "Dispose" or "System.IDisposable.Dispose"
                            && signature.ReturnType == CliType.Void
                            && signature.ParameterTypes.Length == 0;
                    })
                    .ToArray();
                if (candidates.Length == 1)
                {
                    legacyDispatchBindings++;
                    var legacy = Discover(candidates[0], context: TypeContext(type));
                    // With a second resolver present, its answer must agree with the legacy one.
                    if (bindingResolver != null)
                    {
                        var candidate = ResolverDisposer(actual.Kind == TypeKind.Boxed ? actual.Element! : actual)!;
                        CompareResolution(
                            "dispose",
                            ExportBindingType(actual.Kind == TypeKind.Boxed ? actual.Element! : actual),
                            Binding(legacy.Handle, legacy.Generic),
                            Binding(candidate.Handle, candidate.Generic)
                        );
                    }
                    disposers.Add((actual, legacy));
                    break;
                }
            }
            if (!disposers.Any(disposer => disposer.Type == actual))
                throw new CompilationException("IDisposable implementation was not found");
        }
        return methods.Count != methodCountBefore;
    }

    /// <summary>
    /// Emits <c>void @ha_dispose_dispatch(ptr %ctx, ptr %object)</c>: a chain of exact-type comparisons, one
    /// per entry of <see cref="disposers"/>, each followed by a direct call of that type's Dispose method.
    /// </summary>
    private void EmitDisposers(StringBuilder output)
    {
        if (!needsDispose)
            return;
        output.AppendLine("define void @ha_dispose_dispatch(ptr %ctx, ptr %object) {\nentry:");
        // Numbers the cases to keep value and label names unique.
        int caseIndex = 0;
        foreach (var (type, method) in disposers)
        {
            // Compare the object's type with this case's type descriptor; on a match fall into "call{caseIndex}".
            output.AppendLine(
                $"  %match{caseIndex} = call i32 @ha_object_type_equals(ptr %object, ptr {TypeInfo(type)})\n  %ok{caseIndex} = icmp ne i32 %match{caseIndex}, 0\n  br i1 %ok{caseIndex}, label %call{caseIndex}, label %next{caseIndex}\ncall{caseIndex}:"
            );
            // The "this" argument. A struct's Dispose takes a byref, so for a box EmitBoxedReceiver
            // builds a byref to the value stored inside the box; a class method takes the object itself.
            string receiver =
                type.Kind == TypeKind.Boxed
                    ? EmitBoxedReceiver(output, type, "%object", "dispose" + caseIndex)
                    : "%object";
            output.AppendLine(
                $"  call void @{method.Symbol}(ptr %ctx, {method.Arguments[0].Llvm} {receiver})\n  ret void\nnext{caseIndex}:"
            );
            ++caseIndex;
        }
        // The object matched no case (this includes a null object): raise exception kind 12
        // (InvalidOperationException).
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 12)\n  ret void\n}");
    }
}
