using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private static bool NativeScalar(CliType type) => type.IsNativeInteger || type.Kind is TypeKind.Int32 or TypeKind.UInt32 or TypeKind.Int64 or TypeKind.UInt64 or TypeKind.Single or TypeKind.Double;
    private static string NativeType(CliType type) => type.IsByRef ? "ptr" : type.Llvm;
    private MethodModel? activeMethod;
    private readonly Dictionary<(MethodDefinitionHandle,string),MethodModel> instances = [];
    private readonly Dictionary<(MethodDefinitionHandle,int),MethodModel> callTargets = [];
    private GenericContext TypeContext(CliType type) => new(type.GenericArguments ?? [],[]);
    private CliType MethodOwner(TypeDefinitionHandle definition,GenericContext context) => signatures.Construct(DefinedType(definition),context.Types);
    private CliType ResolveOwner(EntityHandle owner,GenericContext context) => owner.Kind switch {
        HandleKind.TypeDefinition => MethodOwner((TypeDefinitionHandle)owner,context.Types.Length == metadata.GetTypeDefinition((TypeDefinitionHandle)owner).GetGenericParameters().Count ? context : GenericContext.Empty),
        HandleKind.TypeSpecification => metadata.GetTypeSpecification((TypeSpecificationHandle)owner).DecodeSignature(signatures,context),
        HandleKind.TypeReference => ResolveReferenceOwner((TypeReferenceHandle)owner),
        _ => throw new CompilationException("External type has no local implementation")
    };
    private CliType ResolveReferenceOwner(TypeReferenceHandle handle) {
        var type=signatures.GetTypeFromReference(metadata,handle,(byte)SignatureTypeKind.Class);
        var reference=metadata.GetTypeReference(handle);
        return !type.Definition.IsNil ? type : throw new CompilationException($"External type {metadata.GetString(reference.Namespace)}.{metadata.GetString(reference.Name)} has no local implementation");
    }
    private MethodModel ResolveMethod(Instruction ins,MethodModel caller)
    {
        if(ResolveRuntimeTypeMember(ins) is {} typeMember)return typeMember;
        if(ResolveRuntimeArrayCreation(ins) is {} runtimeArray)return runtimeArray;
        if(ResolveTypeEnumAlgorithm(ins) is {} typeEnumeration)return typeEnumeration;
        if(ResolveFloatingFormat(ins,caller) is {} floating)return floating;
        if(ResolveIntegerFormat(ins,caller) is {} integerFormat)return integerFormat;
        if(ResolveIntegerParse(ins) is {} integerParse)return integerParse;
        if(ResolveEnumAlgorithm(ins,caller) is {} enumeration)return enumeration;
        if(ResolveArrayAlgorithm(ins,caller) is {} algorithm) return algorithm;
        if(ResolveNullableOrder(ins,caller) is {} order)return order;
        if (ConstrainedDisposalReceiver(caller, ins) is { } disposable) return ConcreteDisposer(disposable);
        if (resolverMode == MethodResolverMode.DotNet) return DiscoverBinding(QueryMethod(ins, caller));
        legacyMethodBindings++;
        var token = MetadataTokens.EntityHandle(ins.Operand);
        CliType[] methodArguments = [];
        if (token.Kind == HandleKind.MethodSpecification)
        {
            var spec = metadata.GetMethodSpecification((MethodSpecificationHandle)token);
            methodArguments = spec.DecodeSignature(signatures,caller.Generic).ToArray();
            token = spec.Method;
        }
        if (token.Kind == HandleKind.MemberReference)
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)token);
            var owner = ResolveOwner(member.Parent,caller.Generic);
            var context = new GenericContext(owner.GenericArguments ?? [],methodArguments);
            var signature = member.DecodeMethodSignature(signatures,context);
            var candidates = metadata.GetTypeDefinition(owner.Definition).GetMethods().Where(h => {
                var d = metadata.GetMethodDefinition(h);
                if (metadata.GetString(d.Name) != metadata.GetString(member.Name)) return false;
                var s = d.DecodeSignature(signatures,context);
                return s.Header.IsInstance == signature.Header.IsInstance && s.GenericParameterCount == signature.GenericParameterCount &&
                    s.ParameterTypes.SequenceEqual(signature.ParameterTypes) && s.ReturnType == signature.ReturnType;
            }).ToArray();
            bool declarationSelected = false;
            if (candidates.Length > 1) {
                // Preserve declaration identity before generic substitution.
                byte[] declaration = metadata.GetBlobBytes(member.Signature);
                var exact = candidates.Where(h => metadata.GetBlobBytes(metadata.GetMethodDefinition(h).Signature).SequenceEqual(declaration)).ToArray();
                if (exact.Length == 1) { candidates = exact; declarationSelected = true; }
            }
            if (candidates.Length != 1) throw new CompilationException("Generic member must resolve to exactly one local method");
            return BindMethod(ins, caller, candidates[0], context, declarationSelected);
        }
        if (token.Kind != HandleKind.MethodDefinition) throw new CompilationException($"Unsupported external method at IL_{ins.Offset:x4}");
        var mh = (MethodDefinitionHandle)token;
        var types = metadata.GetMethodDefinition(mh).GetDeclaringType() == metadata.GetMethodDefinition(caller.Handle).GetDeclaringType() ? caller.Generic.Types : [];
        return BindMethod(ins, caller, mh, new(types,methodArguments));
    }
    private (FieldDefinitionHandle Handle,CliType Owner) ResolveField(Instruction ins)
    {
        if (resolverMode == MethodResolverMode.DotNet) return QueryField(ins);
        var legacy = ResolveFieldLegacy(ins);
        if (bindingResolver != null) {
            var candidate = QueryField(ins);
            CompareResolution("field", new { caller = activeMethod?.Symbol, ilOffset = ins.Offset, token = ins.Operand },
                ExportField(legacy), ExportField(candidate));
        }
        return legacy;
    }
    private (FieldDefinitionHandle Handle,CliType Owner) ResolveFieldLegacy(Instruction ins)
    {
        legacyFieldBindings++;
        var token = MetadataTokens.EntityHandle(ins.Operand);
        if (token.Kind == HandleKind.FieldDefinition)
        {
            var h = (FieldDefinitionHandle)token; var declaring = metadata.GetFieldDefinition(h).GetDeclaringType();
            var context = activeMethod != null && metadata.GetMethodDefinition(activeMethod.Handle).GetDeclaringType() == declaring ? activeMethod.Generic : GenericContext.Empty;
            return (h,MethodOwner(declaring,context));
        }
        if (token.Kind == HandleKind.MemberReference)
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)token);
            var owner = ResolveOwner(member.Parent,activeMethod?.Generic ?? GenericContext.Empty);
            var fields = metadata.GetTypeDefinition(owner.Definition).GetFields().Where(h => metadata.GetString(metadata.GetFieldDefinition(h).Name) == metadata.GetString(member.Name)).ToArray();
            if (fields.Length == 1) return (fields[0],owner);
        }
        throw new CompilationException("Unresolved field");
    }
}
