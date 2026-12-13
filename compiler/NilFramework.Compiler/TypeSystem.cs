using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private string ExceptionTypeMessage(CliType type) => "Exception of type '" + TypeName(type.Definition) + "' was thrown.";
    private int InheritanceDepth(CliType type) => Parent(type) is { } p ? 1 + InheritanceDepth(p) : 0;
    internal CliType DefinedType(TypeDefinitionHandle h) => !objects ? new(IsValueType(h) ? TypeKind.ValueType : TypeKind.Reference,h) : signatures.GetTypeFromDefinition(metadata,h,(byte)(IsValueType(h) ? SignatureTypeKind.ValueType : SignatureTypeKind.Class));
    private bool IsValueType(TypeDefinitionHandle h) { var b = metadata.GetTypeDefinition(h).BaseType; return b.Kind == HandleKind.TypeReference && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)b).Namespace) == "System" && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)b).Name) == "ValueType"; }
    internal bool IsInterface(TypeDefinitionHandle h) => (metadata.GetTypeDefinition(h).Attributes & TypeAttributes.Interface) != 0;
    internal CliType? Parent(CliType type)
    {
        if (type.Kind is TypeKind.Exception or TypeKind.ValueType) return null;
        if(type.Kind==TypeKind.Delegate)return CliType.Object;
        if (type.Definition.IsNil) return null;
        var parent = metadata.GetTypeDefinition(type.Definition).BaseType;
        return parent.IsNil ? null : parent.Kind switch {
            HandleKind.TypeDefinition => DefinedType((TypeDefinitionHandle)parent),
            HandleKind.TypeSpecification => metadata.GetTypeSpecification((TypeSpecificationHandle)parent).DecodeSignature(signatures,TypeContext(type)),
            HandleKind.TypeReference => signatures.GetTypeFromReference(metadata, (TypeReferenceHandle)parent, (byte)SignatureTypeKind.Class),
            _ => throw new CompilationException("Unsupported base type")
        };
    }
    private CliType ImplementedInterface(EntityHandle handle,CliType owner) => handle.Kind switch {
        HandleKind.TypeDefinition => DefinedType((TypeDefinitionHandle)handle),
        HandleKind.TypeSpecification => metadata.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(signatures,TypeContext(owner)),
        // Normalized library IL can retain a TypeRef to a profile interface
        // whose definition is now in the merged image. Resolve that identity
        // exactly as for signatures; never treat an arbitrary box as assignable.
        HandleKind.TypeReference => signatures.GetTypeFromReference(metadata,(TypeReferenceHandle)handle,(byte)SignatureTypeKind.Class),
        _ => throw new CompilationException("Unsupported interface metadata handle")
    };
    internal bool Accepts(CliType expected, CliType actual)
    {
        if (expected.Accepts(actual)) return true;
        if(!expected.Definition.IsNil && expected.Definition==actual.Definition && (IsInterface(expected.Definition) || expected.Kind==TypeKind.Delegate) && expected.GenericArguments is {} wanted && actual.GenericArguments is {} supplied && wanted.Length==supplied.Length){
            bool valid=true;int index=0;
            foreach(var handle in metadata.GetTypeDefinition(expected.Definition).GetGenericParameters()){
                var variance=metadata.GetGenericParameter(handle).Attributes & GenericParameterAttributes.VarianceMask;
                if(index>=wanted.Length){valid=false;break;}
                var target=wanted[index];var source=supplied[index++];
                if(target==source)continue;
                if(!target.IsReference || !source.IsReference || (variance==GenericParameterAttributes.Covariant?!Accepts(target,source):variance==GenericParameterAttributes.Contravariant?!Accepts(source,target):true)){valid=false;break;}
            }
            if(valid && index==wanted.Length)return true;
        }
        if (expected.Kind==TypeKind.Array && actual.Kind==TypeKind.Array)
            return ReducedArrayElement(expected.Element!,actual.Element!) || expected.Element!.IsReference && actual.Element!.IsReference && Accepts(expected.Element,actual.Element);
        if (expected==CliType.ValueTypeBase && actual.Kind==TypeKind.Boxed) return true;
        if (expected==CliType.ValueTypeBase && actual==CliType.EnumBase) return true;
        if (expected==CliType.EnumBase && actual.Kind==TypeKind.Boxed) return actual.Element!.IsEnum;
        if (actual.Kind==TypeKind.Array && !expected.Definition.IsNil && IsInterface(expected.Definition)) {
            var definition=metadata.GetTypeDefinition(expected.Definition);
            string ns=metadata.GetString(definition.Namespace), name=metadata.GetString(definition.Name);
            if (ns=="System.Collections" && name is "IEnumerable" or "ICollection" or "IList") return true;
            if (ns=="System.Collections.Generic" && name is "IEnumerable`1" or "ICollection`1" or "IList`1" or "IReadOnlyCollection`1" or "IReadOnlyList`1")
                return expected.GenericArguments is { Length:1 } args && (args[0]==actual.Element || ReducedArrayElement(args[0],actual.Element!) || args[0].IsReference && actual.Element!.IsReference && Accepts(args[0],actual.Element));
        }
        if (actual.Kind==TypeKind.Boxed) {
            var value=actual.Element!;
            if (expected==CliType.Disposable) return ImplementsDisposable(value);
            if (!expected.Definition.IsNil && IsInterface(expected.Definition) && !value.Definition.IsNil)
                return metadata.GetTypeDefinition(value.Definition).GetInterfaceImplementations().Any(h => {
                    var implemented=metadata.GetInterfaceImplementation(h).Interface;
                    var type=ImplementedInterface(implemented,value);
                    return Accepts(expected,type);
                });
            return false;
        }
        if (expected == CliType.Disposable && actual.IsReference) return ImplementsDisposable(actual);
        if (!expected.IsReference || !actual.IsReference || actual.Definition.IsNil) return false;
        if (!expected.Definition.IsNil && IsInterface(expected.Definition))
            foreach (var ih in metadata.GetTypeDefinition(actual.Definition).GetInterfaceImplementations())
            {
                var implemented = metadata.GetInterfaceImplementation(ih).Interface;
                var interfaceType = ImplementedInterface(implemented,actual);
                if (Accepts(expected, interfaceType)) return true;
            }
        return Parent(actual) is { } parent && Accepts(expected, parent);
    }
    private static bool ReducedArrayElement(CliType expected,CliType actual)
    {
        if(expected.IsNativeInteger || actual.IsNativeInteger)return expected.IsNativeInteger && actual.IsNativeInteger && expected.Bits==actual.Bits;
        int Width(CliType type)=>type.Kind switch {TypeKind.Byte or TypeKind.SByte=>8,TypeKind.Int16 or TypeKind.UInt16=>16,TypeKind.Int32 or TypeKind.UInt32=>32,TypeKind.Int64 or TypeKind.UInt64=>64,_=>0};
        int width=Width(expected);return width!=0 && width==Width(actual);
    }
    internal CliType CommonType(CliType a, CliType b)
    {
        if (Accepts(a,b)) return a;
        if (Accepts(b,a)) return b;
        if (a.Kind==TypeKind.Boxed && a.Element!.IsEnum && b.Kind==TypeKind.Boxed && b.Element!.IsEnum) return CliType.EnumBase;
        for (var parent = Parent(a); parent != null; parent = Parent(parent))
            if (Accepts(parent,b)) return parent;
        return a.Kind == TypeKind.Exception && b.Kind == TypeKind.Exception ? CliType.Exception : CliType.Object;
    }
    private IEnumerable<int[]> ReferencePaths(ClassLayout layout)
    {
        if (layout.Base is { Definition.IsNil:false } parent) foreach (var path in ReferencePaths(Layout(parent))) yield return new[] {0}.Concat(path).ToArray();
        if (layout.Base?.Kind == TypeKind.Exception) for (int i=1;i<=3;i++) yield return [0,i];
        foreach (var field in layout.Fields) {
            if (field.Type.IsReference) yield return [field.Index];
            else if (field.Type.Kind == TypeKind.ValueType) foreach (var path in ReferencePaths(Layout(field.Type))) yield return new[] {field.Index}.Concat(path).ToArray();
        }
    }
    private string TypeInfo(CliType type) => type.Kind==TypeKind.Delegate ? (!type.Definition.IsNil ? "@"+DelegateDescriptor(type) : type.Token==0 ? "@ha_action_type" : "@ha_pin_callback_type") : type.Kind==TypeKind.Boxed ? "@"+BoxSymbol(type.Element!)+"_info" : Boxable(type) && type.Kind!=TypeKind.ValueType ? "@"+ValueSymbol(type)+"_info" : type.Kind == TypeKind.Exception
        ? $"getelementptr ([19 x %ha_type_info], ptr @ha_exception_types, i32 0, i32 {type.Token-1})"
        : type == CliType.String ? "@ha_string_type" : type.Kind == TypeKind.Array ? "@" + arrays[type] : type == CliType.Object ? "@ha_base_object_info" : "@" + Layout(type).Symbol + "_info";
    private bool IsAbstract(MethodModel method) => (metadata.GetMethodDefinition(method.Handle).Attributes & MethodAttributes.Abstract) != 0;
    private bool IsVirtual(MethodModel method) => (metadata.GetMethodDefinition(method.Handle).Attributes & MethodAttributes.Virtual) != 0;
    private readonly Dictionary<MethodDefinitionHandle, List<(CliType Type, MethodModel Implementation)>> dispatch = [];
    private void DiscoverDispatch()
    {
        bool changed;
        do {
            int count = methods.Count;
            int layoutCount = layouts.Count, boxCount = boxedValues.Count;
            var targets = methods.Values.Where(m => IsVirtual(m) && !m.Arguments[0].IsByRef).ToArray();
            var concrete = ReferenceCandidates().ToArray();
            foreach (var target in targets)
            {
                if (!dispatch.TryGetValue(target.Identity, out var entries)) dispatch.Add(target.Identity, entries = []);
                foreach (var type in concrete)
                {
                    if (!Accepts(target.Arguments[0],type) || entries.Any(e => e.Type == type)) continue;
                    var implementation = type.Kind==TypeKind.Array ? ResolveArrayInterface(type,target) : ResolveImplementation(type.Kind==TypeKind.Boxed ? type.Element! : type,target);
                    entries.Add((type,implementation));
                }
            }
            DiscoverDisposers();
            DiscoverObjectEquality();
            DiscoverEnumStrings();
            changed = methods.Count != count || layouts.Count != layoutCount || boxedValues.Count != boxCount;
        } while (changed);
    }
    private MethodDefinitionHandle ResolveOverride(CliType type, MethodModel target)
    {
        for (var current = type; current != null && !current.Definition.IsNil; current = Parent(current))
        {
            var td = metadata.GetTypeDefinition(current.Definition);
            // An implementation that names the method itself wins over one found by name: a collection also
            // implements the IEnumerable of the reference library, which has the same name and signature.
            foreach (var ih in td.GetMethodImplementations())
            {
                var impl = metadata.GetMethodImplementation(ih);
                if (impl.MethodDeclaration == target.Handle && impl.MethodBody.Kind == HandleKind.MethodDefinition) return (MethodDefinitionHandle)impl.MethodBody;
            }
            foreach (var ih in td.GetMethodImplementations())
            {
                var impl = metadata.GetMethodImplementation(ih);
                if (impl.MethodDeclaration.Kind == HandleKind.MemberReference && impl.MethodBody.Kind == HandleKind.MethodDefinition) {
                    var declaration = metadata.GetMemberReference((MemberReferenceHandle)impl.MethodDeclaration);
                    if (declaration.Parent.Kind is HandleKind.TypeDefinition or HandleKind.TypeSpecification or HandleKind.TypeReference &&
                        metadata.GetString(declaration.Name) == metadata.GetString(metadata.GetMethodDefinition(target.Handle).Name) &&
                        ResolveOwner(declaration.Parent, TypeContext(current)) is { } declarationOwner && declarationOwner == target.Arguments[0]) {
                        var signature = declaration.DecodeMethodSignature(signatures, new GenericContext(declarationOwner.GenericArguments??[],target.Generic.Methods));
                        if (signature.ParameterTypes.SequenceEqual(target.Signature.ParameterTypes) && signature.ReturnType == target.Signature.ReturnType)
                            return (MethodDefinitionHandle)impl.MethodBody;
                    }
                }
            }
            foreach (var mh in td.GetMethods())
            {
                var md = metadata.GetMethodDefinition(mh);
                if (metadata.GetString(md.Name) != metadata.GetString(metadata.GetMethodDefinition(target.Handle).Name)) continue;
                if(md.GetGenericParameters().Count!=target.Generic.Methods.Length)continue;
                var sig = md.DecodeSignature(signatures,new GenericContext(current.GenericArguments??[],target.Generic.Methods));
                if (sig.ParameterTypes.SequenceEqual(target.Signature.ParameterTypes) && sig.ReturnType == target.Signature.ReturnType &&
                    (md.Attributes & MethodAttributes.Static) == 0 && (md.Attributes & MethodAttributes.Abstract) == 0)
                {
                    if (IsInterface(target.Arguments[0].Definition) || mh == target.Handle || ((md.Attributes & MethodAttributes.Virtual) != 0 && VirtualSlotRoot(mh,current,target.Generic.Methods) == VirtualSlotRoot(target.Handle,target.Arguments[0],target.Generic.Methods))) return mh;
                }
            }
        }
        if ((metadata.GetMethodDefinition(target.Handle).Attributes & MethodAttributes.Abstract) == 0) return target.Handle;
        throw new CompilationException($"Missing implementation of {target.Name} on {type}");
    }
    private GenericContext OwnerContext(CliType actual,MethodDefinitionHandle method)
    {
        var declaring = metadata.GetMethodDefinition(method).GetDeclaringType();
        for (var type=actual;type!=null;type=Parent(type)) if (type.Definition==declaring) return TypeContext(type);
        throw new CompilationException("Method owner is not in the receiver hierarchy");
    }
    private MethodDefinitionHandle VirtualSlotRoot(MethodDefinitionHandle method,CliType owner,CliType[]? methodArguments=null)
    {
        var definition=metadata.GetMethodDefinition(method);
        if ((definition.Attributes & MethodAttributes.NewSlot)!=0) return method;
        methodArguments??=[];
        var signature=definition.DecodeSignature(signatures,new GenericContext(owner.GenericArguments??[],methodArguments));
        for (var parent=Parent(owner); parent!=null && !parent.Definition.IsNil;parent=Parent(parent))
            foreach (var candidate in metadata.GetTypeDefinition(parent.Definition).GetMethods()) {
                var md=metadata.GetMethodDefinition(candidate);
                if ((md.Attributes & MethodAttributes.Virtual)==0 || metadata.GetString(md.Name)!=metadata.GetString(definition.Name)) continue;
                if(md.GetGenericParameters().Count!=methodArguments.Length)continue;
                var sig=md.DecodeSignature(signatures,new GenericContext(parent.GenericArguments??[],methodArguments));
                if (sig.ParameterTypes.SequenceEqual(signature.ParameterTypes) && sig.ReturnType==signature.ReturnType) return VirtualSlotRoot(candidate,parent,methodArguments);
            }
        return method;
    }
    private void EmitDispatch(StringBuilder output)
    {
        foreach (var (handle, entries) in dispatch)
        {
            var target = methods[handle];
            var parameters = target.Arguments.Select((t,i) => $"{t.Llvm} %d{i}");
            output.AppendLine($"define {target.Signature.ReturnType.Llvm} @{target.Symbol}_dispatch(ptr %ctx, {string.Join(", ",parameters)}) {{\nentry:");
            int i = 0;
            // Exact dynamic-type checks avoid inherited implementations shadowing overrides.
            foreach (var (type, implementation) in entries)
            {
                output.AppendLine($"  %match{i} = call i32 @ha_object_type_equals(ptr %d0, ptr {TypeInfo(type)})\n  %ok{i} = icmp ne i32 %match{i}, 0\n  br i1 %ok{i}, label %call{i}, label %next{i}\ncall{i}:");
                string receiver=type.Kind==TypeKind.Boxed ? EmitBoxedReceiver(output,type,"%d0","dispatch"+i) : "%d0";
                var args = implementation.Arguments.Select((t,j) => $"{t.Llvm} {(j==0 ? receiver : "%d"+j)}").Prepend("ptr %ctx");
                string call = $"call {implementation.Signature.ReturnType.Llvm} @{implementation.Symbol}({string.Join(", ",args)})";
                output.AppendLine(target.Signature.ReturnType == CliType.Void ? $"  {call}\n  ret void" : $"  %result{i} = {call}\n  ret {target.Signature.ReturnType.Llvm} %result{i}");
                output.AppendLine($"next{i}:"); ++i;
            }
            output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 12)");
            output.AppendLine(target.Signature.ReturnType == CliType.Void ? "  ret void\n}" : $"  ret {target.Signature.ReturnType.Llvm} {target.Signature.ReturnType.Zero}\n}}");
        }
    }
}
