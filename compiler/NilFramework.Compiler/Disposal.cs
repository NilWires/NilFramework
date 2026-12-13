using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    // Roslyn foreach/using over a concrete struct calls IDisposable through a
    // constrained byref. Resolve it directly: boxing would lose mutations and
    // allocate on an otherwise allocation-free enumerator cleanup path.
    private CliType? ConstrainedDisposalReceiver(MethodModel? caller, Instruction call)
    {
        if (caller == null) return null;
        int index = caller.Instructions.FindIndex(i => i.Offset == call.Offset);
        if (index < 1 || caller.Instructions[index - 1].Op != System.Reflection.Emit.OpCodes.Constrained) return null;
        var token = System.Reflection.Metadata.Ecma335.MetadataTokens.EntityHandle(call.Operand);
        if (token.Kind != HandleKind.MemberReference || !IsDisposalMember(metadata.GetMemberReference((MemberReferenceHandle)token))) return null;
        var type = TokenType(caller.Instructions[index - 1]);
        if (type.Kind != TypeKind.ValueType || type.Definition.IsNil || !ImplementsDisposable(type))
            throw new CompilationException("constrained IDisposable requires a local struct implementation");
        return type;
    }

    private MethodModel ConcreteDisposer(CliType type)
    {
        if (resolverMode == MethodResolverMode.DotNet) return ResolverDisposer(type)!;
        legacyDispatchBindings++;
        var legacy = ConcreteDisposerLegacy(type);
        if (bindingResolver != null) { var candidate = ResolverDisposer(type)!; CompareResolution("dispose", ExportBindingType(type), Binding(legacy.Handle, legacy.Generic), Binding(candidate.Handle, candidate.Generic)); }
        return legacy;
    }
    private MethodModel ConcreteDisposerLegacy(CliType type)
    {
        var definition = metadata.GetTypeDefinition(type.Definition);
        var explicitBodies = definition.GetMethodImplementations().Select(metadata.GetMethodImplementation)
            .Where(implementation => implementation.MethodDeclaration.Kind == HandleKind.MemberReference &&
                IsDisposalMember(metadata.GetMemberReference((MemberReferenceHandle)implementation.MethodDeclaration)))
            .Select(implementation => implementation.MethodBody).ToArray();
        if (explicitBodies.Length != 0) {
            if (explicitBodies.Length != 1 || explicitBodies[0].Kind != HandleKind.MethodDefinition)
                throw new CompilationException("constrained IDisposable has an invalid explicit implementation mapping");
            return Discover((MethodDefinitionHandle)explicitBodies[0], context: TypeContext(type));
        }
        var candidates = definition.GetMethods().Where(h => {
            var method = metadata.GetMethodDefinition(h);
            if (metadata.GetString(method.Name) != "Dispose" || (method.Attributes & System.Reflection.MethodAttributes.Static) != 0 ||
                (method.Attributes & System.Reflection.MethodAttributes.MemberAccessMask) != System.Reflection.MethodAttributes.Public) return false;
            var signature = method.DecodeSignature(signatures, TypeContext(type));
            return signature.ReturnType == CliType.Void && signature.ParameterTypes.Length == 0;
        }).ToArray();
        if (candidates.Length != 1) throw new CompilationException("constrained IDisposable must resolve to one local Dispose implementation");
        return Discover(candidates[0], context: TypeContext(type));
    }

    private bool needsDispose;
    private readonly List<(CliType Type,MethodModel Method)> disposers = [];
    private bool ImplementsDisposable(CliType type)
    {
        if (type.Definition.IsNil) return type == CliType.Disposable;
        foreach (var ih in metadata.GetTypeDefinition(type.Definition).GetInterfaceImplementations())
        {
            var implemented = metadata.GetInterfaceImplementation(ih).Interface;
            if (implemented.Kind == HandleKind.TypeReference) {
                var reference = metadata.GetTypeReference((TypeReferenceHandle)implemented);
                if (metadata.GetString(reference.Namespace) == "System" && metadata.GetString(reference.Name) == "IDisposable") return true;
            }
            if (implemented.Kind == HandleKind.TypeDefinition && ImplementsDisposable(DefinedType((TypeDefinitionHandle)implemented))) return true;
            if (implemented.Kind == HandleKind.TypeSpecification && ImplementsDisposable(metadata.GetTypeSpecification((TypeSpecificationHandle)implemented).DecodeSignature(signatures, TypeContext(type)))) return true;
        }
        return Parent(type) is { } parent && ImplementsDisposable(parent);
    }
    private bool IsDisposalMember(MemberReference member)
    {
        if (member.Parent.Kind != HandleKind.TypeReference) return false;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(owner.Namespace) != "System" || metadata.GetString(owner.Name) != "IDisposable" || metadata.GetString(member.Name) != "Dispose") return false;
        var signature = member.DecodeMethodSignature(signatures,null);
        return signature.Header.IsInstance && signature.ReturnType == CliType.Void && signature.ParameterTypes.Length == 0;
    }
    private RuntimeIntrinsic? DisposalIntrinsic(MemberReference member)
    {
        if (!IsDisposalMember(member)) return null;
        needsDispose = true;
        return new("ha_dispose_dispatch",[CliType.Disposable],CliType.Void,Receiver:true);
    }
    private bool DiscoverDisposers()
    {
        if (!needsDispose) return false;
        int count = methods.Count;
        foreach (var actual in ReferenceCandidates().ToArray().Where(t => ImplementsDisposable(t.Kind==TypeKind.Boxed ? t.Element! : t)))
        {
            if (disposers.Any(d => d.Type == actual)) continue;
            if (resolverMode == MethodResolverMode.DotNet) { disposers.Add((actual, ResolverDisposer(actual.Kind==TypeKind.Boxed ? actual.Element! : actual)!)); continue; }
            for (var type = actual.Kind==TypeKind.Boxed ? actual.Element! : actual; type != null && !type.Definition.IsNil; type = Parent(type)) {
                var candidates = metadata.GetTypeDefinition(type.Definition).GetMethods().Where(h => {
                    var method = metadata.GetMethodDefinition(h); string name = metadata.GetString(method.Name);
                    if (name is not ("Dispose" or "System.IDisposable.Dispose")) return false;
                    var signature = method.DecodeSignature(signatures,TypeContext(type));
                    return name is "Dispose" or "System.IDisposable.Dispose" && signature.ReturnType == CliType.Void && signature.ParameterTypes.Length == 0;
                }).ToArray();
                if (candidates.Length == 1) {
                    legacyDispatchBindings++;
                    var legacy = Discover(candidates[0],context:TypeContext(type));
                    if (bindingResolver != null) { var candidate = ResolverDisposer(actual.Kind==TypeKind.Boxed ? actual.Element! : actual)!; CompareResolution("dispose", ExportBindingType(actual.Kind==TypeKind.Boxed ? actual.Element! : actual), Binding(legacy.Handle, legacy.Generic), Binding(candidate.Handle, candidate.Generic)); }
                    disposers.Add((actual,legacy)); break; }
            }
            if (!disposers.Any(d => d.Type == actual)) throw new CompilationException("IDisposable implementation was not found");
        }
        return methods.Count != count;
    }
    private void EmitDisposers(StringBuilder output)
    {
        if (!needsDispose) return;
        output.AppendLine("define void @ha_dispose_dispatch(ptr %ctx, ptr %object) {\nentry:");
        int i=0;
        foreach (var (type,method) in disposers) {
            output.AppendLine($"  %match{i} = call i32 @ha_object_type_equals(ptr %object, ptr {TypeInfo(type)})\n  %ok{i} = icmp ne i32 %match{i}, 0\n  br i1 %ok{i}, label %call{i}, label %next{i}\ncall{i}:");
            string receiver=type.Kind==TypeKind.Boxed ? EmitBoxedReceiver(output,type,"%object","dispose"+i) : "%object";
            output.AppendLine($"  call void @{method.Symbol}(ptr %ctx, {method.Arguments[0].Llvm} {receiver})\n  ret void\nnext{i}:"); ++i;
        }
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 12)\n  ret void\n}");
    }
}
