using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text.Json;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private static readonly JsonSerializerOptions BindingJson = new() { MaxDepth = 16384 };
    private IMethodBindingResolver? bindingResolver;
    private MethodResolverMode resolverMode;
    private readonly List<object> bindingAudit = [];
    private int declarationSignatureSelections;
    private BindingType ExportBindingType(CliType type)
    {
        if (type.IsEnum) return new("Local", MetadataTokens.GetToken(type.EnumDefinition));
        if (!type.Definition.IsNil) return new("Local", MetadataTokens.GetToken(type.Definition), Arguments:type.GenericArguments?.Select(ExportBindingType).ToArray());
        if (type.Kind == TypeKind.Array) return new("Array", Element:ExportBindingType(type.Element!));
        if (type.IsByRef) return new("ByRef", Element:ExportBindingType(type.Element!));
        string? name = type == CliType.Disposable ? "IDisposable" : type.Kind switch {
            TypeKind.Reference when type == CliType.Object => "Object",
            TypeKind.NativeInt=>"IntPtr",TypeKind.NativeUInt=>"UIntPtr", TypeKind.ValueTypeBase => "ValueType", TypeKind.EnumBase => "Enum", TypeKind.ArrayBase => "Array", TypeKind.Exception => ExceptionTypes.Name(type.Token),
            TypeKind.Delegate when type == CliType.Action => "Action",
            TypeKind.Delegate when type == CliType.PinCallback => "System.Device.Gpio.PinChangeEventHandler",
            TypeKind.String or TypeKind.Int32 or TypeKind.UInt32 or TypeKind.Int64 or TypeKind.UInt64 or TypeKind.Boolean or
                TypeKind.Char or TypeKind.Byte or TypeKind.SByte or TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Single or TypeKind.Double or TypeKind.Void => type.Kind.ToString(),
            _ => null
        };
        if (name == null) throw new CompilationException("Unsupported target type in resolver context: " + type);
        return new("System", SystemName:name.Contains('.') ? name : "System." + name);
    }
    private CliType ImportBindingType(BindingType value, int depth = 0)
    {
        if (depth > 4096) throw new CompilationException("Resolver returned an excessively nested type");
        if (value.Kind is "Array" or "ByRef") {
            if (value.Element == null) throw new CompilationException("Resolver returned an incomplete element type");
            var element = ImportBindingType(value.Element, depth + 1);
            return value.Kind == "Array" ? signatures.GetSZArrayType(element) : signatures.GetByReferenceType(element);
        }
        if (value.Kind == "Local") {
            var token = MetadataTokens.EntityHandle(value.DefinitionToken);
            if (token.Kind != HandleKind.TypeDefinition) throw new CompilationException("Resolver returned a non-local type token");
            var type = DefinedType((TypeDefinitionHandle)token);
            var arguments = (value.Arguments ?? []).Select(t => ImportBindingType(t, depth + 1)).ToArray();
            if (metadata.GetTypeDefinition((TypeDefinitionHandle)token).GetGenericParameters().Count != arguments.Length)
                throw new CompilationException("Resolver returned an invalid type instantiation arity");
            return signatures.Construct(type, arguments);
        }
        if (value.Kind != "System") throw new CompilationException("Resolver returned an unsupported target type kind: " + value.Kind);
        return value.SystemName switch {
            "System.Object" => CliType.Object, "System.String" => CliType.String, "System.Array" => CliType.ArrayBase, "System.Enum" => CliType.EnumBase, "System.ValueType" => CliType.ValueTypeBase,
            "System.IDisposable" => CliType.Disposable, "System.Action" => CliType.Action,
            "System.Device.Gpio.PinChangeEventHandler" => CliType.PinCallback,
            "System.Void" => CliType.Void, "System.Boolean" => CliType.Boolean, "System.Char" => CliType.Char,
            "System.Byte" => CliType.Byte, "System.SByte" => CliType.SByte, "System.Int16" => CliType.Int16,
            "System.UInt16" => CliType.UInt16, "System.Int32" => CliType.Int32, "System.UInt32" => CliType.UInt32,
            "System.IntPtr"=>CliType.Native(pointerBits),"System.UIntPtr"=>CliType.Native(pointerBits,true), "System.Int64" => CliType.Int64, "System.UInt64" => CliType.UInt64, "System.Single" => CliType.Single, "System.Double" => CliType.Double,
            { } name when name.StartsWith("System.") && ExceptionTypes.Resolve(name[7..]) is { } exception => exception,
            _ => throw new CompilationException("Resolver type is outside the target profile: " + value.SystemName)
        };
    }
    private MethodBinding Binding(MethodDefinitionHandle definition, GenericContext context) => new(MetadataTokens.GetToken(definition),
        context.Types.Select(ExportBindingType).ToArray(), context.Methods.Select(ExportBindingType).ToArray());
    private MethodBinding NormalizeBinding(MethodBinding value)
    {
        var token = MetadataTokens.EntityHandle(value.DefinitionToken);
        if (token.Kind != HandleKind.MethodDefinition) throw new CompilationException("Resolver returned a non-local method token");
        var definition = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        var context = new GenericContext(value.TypeArguments.Select(t => ImportBindingType(t)).ToArray(), value.MethodArguments.Select(t => ImportBindingType(t)).ToArray());
        if (metadata.GetTypeDefinition(definition.GetDeclaringType()).GetGenericParameters().Count != context.Types.Length || definition.GetGenericParameters().Count != context.Methods.Length)
            throw new CompilationException("Resolver returned an invalid method instantiation arity");
        return Binding((MethodDefinitionHandle)token, context);
    }
    private MethodModel BindMethod(Instruction instruction, MethodModel caller, MethodDefinitionHandle definition, GenericContext context, bool declarationSelected = false)
    {
        if (declarationSelected) declarationSignatureSelections++;
        if (bindingResolver == null) return Discover(definition, context:context);
        var legacy = Binding(definition, context);
        var candidate = QueryMethod(instruction, caller);
        bool equal = JsonSerializer.Serialize(legacy, BindingJson) == JsonSerializer.Serialize(candidate, BindingJson);
        bindingAudit.Add(new { caller = caller.Symbol, ilOffset = instruction.Offset, token = instruction.Operand,
            agreement = equal, declarationSelected, legacy, dotnet = candidate });
        if (resolverMode == MethodResolverMode.Shadow && !equal)
            throw new CompilationException($"HA_RESOLVER_MISMATCH {caller.Name} IL_{instruction.Offset:x4}: legacy={JsonSerializer.Serialize(legacy, BindingJson)}; dotnet={JsonSerializer.Serialize(candidate, BindingJson)}");
        var selected = resolverMode == MethodResolverMode.DotNet ? candidate : legacy;
        return DiscoverBinding(selected);
    }
    private MethodModel DiscoverBinding(MethodBinding selected) => Discover((MethodDefinitionHandle)MetadataTokens.EntityHandle(selected.DefinitionToken), context:new(
            selected.TypeArguments.Select(t => ImportBindingType(t)).ToArray(), selected.MethodArguments.Select(t => ImportBindingType(t)).ToArray()));
    private int legacyMethodBindings, legacyFieldBindings, legacyDispatchBindings;
    private MethodBindingRequest Request(Instruction instruction, MethodModel? caller) => new(instruction.Operand,
        caller == null ? 0 : MetadataTokens.GetToken(metadata.GetMethodDefinition(caller.Handle).GetDeclaringType()),
        caller?.Generic.Types.Select(ExportBindingType).ToArray() ?? [], caller?.Generic.Methods.Select(ExportBindingType).ToArray() ?? []);
    private T ResolverCall<T>(string location, Func<T> resolve)
    {
        try { return resolve(); }
        catch (Exception e) { throw new CompilationException(location + ": .NET resolver rejected binding: " + e.Message); }
    }
    private MethodBinding QueryMethod(Instruction instruction, MethodModel caller)
    {
        var candidate = ResolverCall($"{caller.Name} IL_{instruction.Offset:x4}", () => NormalizeBinding(bindingResolver!.Resolve(Request(instruction, caller))));
        if (resolverMode == MethodResolverMode.DotNet) bindingAudit.Add(new { kind = "method", token = instruction.Operand, dotnet = candidate });
        return candidate;
    }
    private FieldBinding ExportField((FieldDefinitionHandle Handle, CliType Owner) field) => new(MetadataTokens.GetToken(field.Handle),
        ExportBindingType(field.Owner), ExportBindingType(metadata.GetFieldDefinition(field.Handle).DecodeSignature(signatures, TypeContext(field.Owner))));
    private (FieldDefinitionHandle Handle, CliType Owner) QueryField(Instruction instruction)
    {
        var result = ResolverCall($"{activeMethod?.Name} IL_{instruction.Offset:x4}", () => {
            var value = bindingResolver!.ResolveField(Request(instruction, activeMethod));
            var handle = MetadataTokens.EntityHandle(value.DefinitionToken);
            if (handle.Kind != HandleKind.FieldDefinition) throw new CompilationException("Resolver returned a non-local field token");
            var definition = metadata.GetFieldDefinition((FieldDefinitionHandle)handle);
            var owner = ImportBindingType(value.Owner);
            if (owner.Definition != definition.GetDeclaringType()) throw new CompilationException("Resolver field owner mismatch");
            var fieldType = definition.DecodeSignature(signatures, TypeContext(owner));
            if (fieldType != ImportBindingType(value.FieldType)) throw new CompilationException("Resolver field type mismatch");
            return ((FieldDefinitionHandle)handle, owner);
        });
        if (resolverMode == MethodResolverMode.DotNet) bindingAudit.Add(new { kind = "field", token = instruction.Operand, dotnet = ExportField(result) });
        return result;
    }
    private void CompareResolution<T>(string kind, object location, T legacy, T candidate)
    {
        bool agreement = JsonSerializer.Serialize(legacy, BindingJson) == JsonSerializer.Serialize(candidate, BindingJson);
        bindingAudit.Add(new { kind, location, agreement, legacy, dotnet = candidate });
        if (!agreement) throw new CompilationException($"HA_RESOLVER_MISMATCH {kind}: {JsonSerializer.Serialize(location, BindingJson)} legacy={JsonSerializer.Serialize(legacy, BindingJson)}; dotnet={JsonSerializer.Serialize(candidate, BindingJson)}");
    }
    private MethodModel ResolveImplementation(CliType receiver, MethodModel target)
    {
        var request = new DispatchBindingRequest(ExportBindingType(receiver), Binding(target.Handle, target.Generic));
        MethodBinding? legacy = null;
        if (resolverMode != MethodResolverMode.DotNet) {
            legacyDispatchBindings++;
            var handle = ResolveOverride(receiver, LegacyDispatchTarget(receiver,target));
            legacy = Binding(handle, new(OwnerContext(receiver, handle).Types, target.Generic.Methods));
        }
        if (bindingResolver == null) return DiscoverBinding(legacy!);
        var candidate = ResolverCall("dispatch " + target.Name, () => NormalizeBinding(bindingResolver.ResolveDispatch(request) ?? throw new CompilationException("Missing dispatch implementation")));
        var candidateDefinition = metadata.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(candidate.DefinitionToken));
        var candidateSignature = candidateDefinition.DecodeSignature(signatures, new GenericContext(
            candidate.TypeArguments.Select(t => ImportBindingType(t)).ToArray(), candidate.MethodArguments.Select(t => ImportBindingType(t)).ToArray()));
        bool Compatible(CliType accepts,CliType provided)=>accepts==provided || accepts.IsReference && provided.IsReference && Accepts(accepts,provided);
        if (!candidateSignature.Header.IsInstance || candidateSignature.ParameterTypes.Length!=target.Signature.ParameterTypes.Length ||
            !candidateSignature.ParameterTypes.Zip(target.Signature.ParameterTypes,Compatible).All(ok=>ok) || !Compatible(target.Signature.ReturnType,candidateSignature.ReturnType))
            throw new CompilationException("Resolver dispatch signature mismatch: " + target.Name);
        if (resolverMode == MethodResolverMode.Shadow) CompareResolution("dispatch", request, legacy, candidate);
        else bindingAudit.Add(new { kind = "dispatch", request, dotnet = candidate });
        return DiscoverBinding(resolverMode == MethodResolverMode.Shadow ? legacy! : candidate);
    }
    private MethodModel? ResolverDisposer(CliType type)
    {
        if (bindingResolver == null) return null;
        var request = new DispatchBindingRequest(ExportBindingType(type), null, "System.IDisposable.Dispose");
        var candidate = ResolverCall("dispose " + type, () => NormalizeBinding(bindingResolver.ResolveDispatch(request) ?? throw new CompilationException("Missing dispatch implementation")));
        if (resolverMode == MethodResolverMode.DotNet) bindingAudit.Add(new { kind = "dispose", request, dotnet = candidate });
        return DiscoverBinding(candidate);
    }

    private MethodModel? ResolveEqualityOverride(CliType type, bool hash, Func<MethodModel?> legacyResolver)
    {
        MethodModel? legacy = null;
        if (resolverMode != MethodResolverMode.DotNet) { legacyDispatchBindings++; legacy = legacyResolver(); }
        if (bindingResolver == null) return legacy;
        var request = new DispatchBindingRequest(ExportBindingType(type), null, hash ? "System.Object.GetHashCode" : "System.Object.Equals");
        var result = ResolverCall("object equality " + type, () => bindingResolver.ResolveDispatch(request));
        var candidate = result == null ? null : NormalizeBinding(result);
        if (resolverMode == MethodResolverMode.Shadow) CompareResolution("objectEquality", request, legacy == null ? null : Binding(legacy.Handle, legacy.Generic), candidate);
        else bindingAudit.Add(new { kind = "objectEquality", request, dotnet = candidate });
        return resolverMode == MethodResolverMode.Shadow ? legacy : candidate == null ? null : DiscoverBinding(candidate);
    }

}
