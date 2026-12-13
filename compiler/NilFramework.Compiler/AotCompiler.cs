using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler : IDisposable
{
    private readonly FileStream stream;
    private readonly PEReader pe;
    private readonly MetadataReader metadata;
    private readonly MetadataReaderProvider? pdbProvider;
    private readonly MetadataReader? pdb;
    private readonly Signatures signatures;
    private readonly Dictionary<MethodDefinitionHandle, MethodModel> methods = [];
    private readonly Dictionary<CliType, ClassLayout> layouts = [];
    private readonly HashSet<CliType> layoutsInProgress=[];
    private readonly Dictionary<MethodDefinitionHandle, ExceptionModel> exceptionModels = [];
    private readonly List<string> debug = [];
    private readonly Dictionary<string, int> files = [];
    private readonly string assemblyPath;
    private readonly bool objects;
    private readonly int pointerBits;
    private readonly bool optimizeManaged;
    /// <summary>Thread.Sleep(Timeout.Infinite) keeps servicing the scheduler instead of being refused.</summary>
    public bool ParkInfiniteSleep { get; init; }
    private readonly bool usbDebug;
    private readonly CompilationLimits limits;
    private int unit, intType, referenceType;
    private string SizeType => pointerBits == 32 ? "i32" : "i64";
    internal bool Objects => objects;

    public AotCompiler(string path, bool experimentalObjects = false, int pointerBits = 32, bool optimizeManaged = false, bool usbDebug = false, CompilationLimits? limits = null, IMethodBindingResolver? methodResolver = null, MethodResolverMode resolverMode = MethodResolverMode.DotNet)
    {
        if (pointerBits is not (32 or 64)) throw new CompilationException("Pointer size must be 32 or 64");
        this.pointerBits = pointerBits;
        objects = experimentalObjects;
        this.optimizeManaged = optimizeManaged;
        if(usbDebug && (!experimentalObjects || pointerBits!=32 || optimizeManaged)) throw new CompilationException("USB debug requires the unoptimized ARM32 managed profile");
        this.usbDebug=usbDebug;
        this.limits = limits ?? new CompilationLimits();
        this.limits.Validate();
        if (!Enum.IsDefined(resolverMode) || (resolverMode == MethodResolverMode.Legacy && methodResolver != null)) throw new CompilationException("Non-legacy resolver mode requires an explicit host resolver");
        bindingResolver = methodResolver; this.resolverMode = resolverMode;
        signatures = new Signatures(objects, this.limits.MaxGenericTypes,pointerBits);
        assemblyPath = Path.GetFullPath(path);
        AssemblyLinker.RequireImplementation(assemblyPath);
        stream = File.OpenRead(assemblyPath);
        pe = new PEReader(stream);
        metadata = pe.GetMetadataReader();
        string pdbPath = Path.ChangeExtension(assemblyPath, ".pdb");
        if (File.Exists(pdbPath))
        {
            pdbProvider = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(pdbPath));
            pdb = pdbProvider.GetMetadataReader();
            var id = new BlobContentId(pdb.DebugMetadataHeader!.Id);
            if (!pe.ReadDebugDirectory().Any(d => d.Type == DebugDirectoryEntryType.CodeView &&
                pe.ReadCodeViewDebugDirectoryData(d).Guid == id.Guid && d.Stamp == id.Stamp))
                throw new CompilationException("Portable PDB does not match the input assembly");
        }
    }

    // LLVM IR and its sidecars are build inputs: they must be byte-identical on
    // every host. Number formatting never follows the user's culture.
    private static T Invariant<T>(Func<T> action)
    {
        var culture=System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
        try{return action();}finally{System.Globalization.CultureInfo.CurrentCulture=culture;}
    }
    public string Compile(string entry)=>Invariant(()=>CompileInvariant(entry));
    private string CompileInvariant(string entry)
    {
        if (bindingResolver == null && resolverMode != MethodResolverMode.Legacy) {
            try { bindingResolver = MethodResolverPlugin.CreateDefault(assemblyPath, limits); ownsBindingResolver = true; }
            catch (Exception e) { throw new CompilationException("Cannot initialize default .NET resolver: " + e.Message); }
        }
        if (methods.Count != 0) throw new CompilationException("Use one compiler instance per compilation");
        var roots = metadata.MethodDefinitions.Where(h => FullName(h) == entry).ToArray();
        if (roots.Length != 1) throw new CompilationException($"Entry '{entry}' must identify exactly one method");
        var root = Discover(roots[0], true);
        if (root.Native || !root.IsStatic) throw new CompilationException("Entry must be a static managed method");
        DiscoverMarshalExports();
        DiscoverDispatch();
        var verified = new Dictionary<MethodDefinitionHandle, VerifiedBody>();
        int previousArrays,previousRuntimeTypes;
        // Typed copy sites determine the needed conversion pairs. Verify each
        // newly reachable body once, then close helper/dispatch reachability.
        do {
            previousArrays=arrays.Count;previousRuntimeTypes=runtimeTypes.Count;
            foreach (var m in methods.Values.Where(m => !m.Native && !IsAbstract(m) && !verified.ContainsKey(m.Identity)).ToArray()) {
                try { activeMethod = m; exceptionModels.Add(m.Identity, new ExceptionModel(this, m)); verified.Add(m.Identity, new IlVerifier(this, m, exceptionModels[m.Identity]).Verify()); }
                catch (CompilationException ex) { throw new CompilationException($"{m.Name}: {ex.Message}"); }
            }
            DiscoverArrayCopies();
            DiscoverDispatch();
            PrepareDelegatePointers();
            PrepareArraySafety();
            DiscoverArrayValues();
            DiscoverArrayAssignments();
            DiscoverObjectTypes();
            DiscoverRuntimeEnumMetadata();
            if(!methods.Values.Any(m=>!m.Native && !IsAbstract(m) && !verified.ContainsKey(m.Identity)))PrepareRuntimeArrayCreation();
        } while(methods.Values.Any(m => !m.Native && !IsAbstract(m) && !verified.ContainsKey(m.Identity)) || runtimeArrayCreation && (arrays.Count!=previousArrays || runtimeTypes.Count!=previousRuntimeTypes));
        AnalyzeBorrowedRoots(verified);
        AnalyzeFrameless(verified);
        AnalyzeFrameless(verified);
        if (objects && (root.Arguments.Append(root.Signature.ReturnType).Any(t => t.IsByRef || t.Kind==TypeKind.ValueType)))
            throw new CompilationException("Native entry requires scalar/reference results and parameters; aggregate/byref exports require an explicit C ABI adapter. Use a managed wrapper entry.");
        int file = FileDebug(assemblyPath);
        unit = AddDebug($"distinct !DICompileUnit(language: DW_LANG_C_plus_plus, file: !{file}, producer: \"NilFramework\", isOptimized: {optimizeManaged.ToString().ToLowerInvariant()}, runtimeVersion: 0, emissionKind: FullDebug)");
        intType = AddDebug("!DIBasicType(name: \"int\", size: 32, encoding: DW_ATE_signed)");
        referenceType = AddDebug($"!DIBasicType(name: \"managed reference\", size: {pointerBits}, encoding: DW_ATE_address)");
        var output = new StringBuilder("; NilFramework - target selected by clang; object profile requires matching pointer width\n");
        output.AppendLine("declare void @llvm.dbg.declare(metadata, metadata, metadata)");
        if (objects) { EmitRuntimeDeclarations(output); EmitStatics(output); }
        EmitMarshallingTypes(output);
        foreach (var group in methods.Values.Where(m => m.Native).GroupBy(m => m.Symbol))
        {
            if(group.Any(m=>m.Marshalled) && group.Select(m=>m.Marshalled+":"+m.Signature.ReturnType+":"+string.Join(",",m.Arguments.Select(t=>t.ToString()))).Distinct().Count()!=1)
                throw new CompilationException($"Conflicting marshalled signatures for '{group.Key}'");
            var declarations = group.Select(m => m.Marshalled ? MarshalDeclaration(m) : $"declare {m.Signature.ReturnType.Llvm} @{m.Symbol}({string.Join(", ", m.Arguments.Select(NativeType))})").Distinct().ToArray();
            if (declarations.Length != 1) throw new CompilationException($"Conflicting imports for '{group.Key}'");
            output.AppendLine(declarations[0]);
        }
        foreach (var m in methods.Values.Where(m => !m.Native && !IsAbstract(m))) { activeMethod = m; EmitMethod(output, m, verified[m.Identity]); }
        if (objects) foreach (var m in methods.Values.Where(m => !m.Native && !IsAbstract(m))) {
            activeMethod=m;
            foreach (var filter in exceptionModels[m.Identity].Handlers.Where(h => h.Filter)) EmitMethod(output,m,verified[m.Identity],filter);
            if (m.Regions.Length!=0) EmitExceptionSearch(output,m,exceptionModels[m.Identity]);
        }
        if (objects) { EmitDispatch(output); EmitDisposers(output); EmitArraySafety(output); EmitArrayCopies(output); EmitArrayClear(output); EmitArrayValues(output); EmitInterfaceTests(output); EmitObjectEquality(output); EmitEnumStrings(output); EmitObjectEnumComparison(output); }
        EmitRuntimeTypeMetadata(output);
        EmitUnicodeCase(output);
        EmitEnumHasFlag(output);
        EmitArrayShapes(output);
        EmitArrayAssignments(output);
        EmitStringArrayConcat(output);
        EmitRuntimeEnumMetadata(output);
        EmitEnumFolds(output);
        EmitObjectTypes(output);
        EmitCallbackThunks(output);
        EmitManagedDelegates(output);
        EmitDelegatePointers(output);
        EmitMarshalImports(output);
        EmitMarshalCallbacks(output);
        EmitMarshalExports(output);
        EmitUsbPoints(output);
        output.AppendLine($"!llvm.dbg.cu = !{{!{unit}}}");
        int dwarf = AddDebug("!{i32 2, !\"Dwarf Version\", i32 4}");
        int version = AddDebug("!{i32 2, !\"Debug Info Version\", i32 3}");
        output.AppendLine($"!llvm.module.flags = !{{!{dwarf}, !{version}}}");
        for (int i = 0; i < debug.Count; i++) output.AppendLine($"!{i} = {debug[i]}");
        return output.ToString();
    }

    private string FullName(MethodDefinitionHandle h)
    {
        var m = metadata.GetMethodDefinition(h);
        return TypeName(m.GetDeclaringType()) + "." + metadata.GetString(m.Name);
    }
    private string TypeName(TypeDefinitionHandle h)
    {
        var t = metadata.GetTypeDefinition(h);
        string ns = metadata.GetString(t.Namespace);
        return (ns.Length == 0 ? "" : ns + ".") + metadata.GetString(t.Name);
    }
    private bool IsSystemObject(EntityHandle h) => h.Kind == HandleKind.TypeReference &&
        metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)h).Namespace) == "System" &&
        metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)h).Name) == "Object";

    internal ClassLayout Layout(TypeDefinitionHandle h) => Layout(DefinedType(h));
    internal ClassLayout Layout(CliType concrete)
    {
        var h = concrete.Definition;
        if (!objects || h.IsNil) throw new CompilationException("Concrete class layout requires the experimental object profile");
        if(layoutsInProgress.Contains(concrete))throw new CompilationException("Recursive value/base type layout is not supported");
        if (layouts.TryGetValue(concrete, out var existing)) return existing;
        var type = metadata.GetTypeDefinition(h);
        if (type.GetGenericParameters().Count != (concrete.GenericArguments?.Length ?? 0) ||
            (!IsValueType(h) && (type.Attributes & TypeAttributes.LayoutMask) != TypeAttributes.AutoLayout))
            throw new CompilationException($"{TypeName(h)}: only closed auto-layout classes and supported value types are allowed");
        foreach (var methodHandle in type.GetMethods())
            if (metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Finalize")
                throw new CompilationException($"{TypeName(h)}: finalizers are not supported");
        var layout = new ClassLayout(concrete, TypeName(h));
        layouts.Add(concrete, layout);
        layoutsInProgress.Add(concrete);
        try {
        layout.Interface = IsInterface(h);
        layout.ValueType = IsValueType(h);
        layout.Base = Parent(concrete);
        if (layout.Base is { Definition.IsNil: false } baseType) Layout(baseType);
        if (Accepts(CliType.Exception,concrete)) RememberLiteral(ExceptionTypeMessage(concrete));
        if (Accepts(CliType.Exception,concrete))
            foreach (var mh in type.GetMethods()) {
                var md=metadata.GetMethodDefinition(mh);
                if ((md.Attributes & MethodAttributes.Virtual)!=0 && (md.Attributes & MethodAttributes.NewSlot)==0 && metadata.GetString(md.Name) is "get_Message" or "get_ParamName")
                    throw new CompilationException("Overriding built-in exception properties is not yet supported");
            }
        foreach (var fieldHandle in type.GetFields())
        {
            var field = metadata.GetFieldDefinition(fieldHandle);
            if ((field.Attributes & FieldAttributes.Static) != 0) continue;
            var fieldType = field.DecodeSignature(signatures,TypeContext(concrete));
            if (fieldType.Kind is TypeKind.Void or TypeKind.DataHandle or TypeKind.ByRef) throw new CompilationException("Unsupported field type");
            if (IsByRefLike(fieldType) && !IsByRefLike(concrete)) throw new CompilationException("Ref-like field requires a ref-like value owner");
            if (fieldType.Kind == TypeKind.ValueType) Layout(fieldType);
            layout.Fields.Add(new(fieldHandle, metadata.GetString(field.Name), fieldType, layout.Fields.Count + (layout.ValueType ? 0 : 1), layout));
        }
        return layout;
        } finally {layoutsInProgress.Remove(concrete);}
    }

    internal FieldModel Field(Instruction ins)
    {
        var (handle,owner) = ResolveField(ins);
        var definition = metadata.GetFieldDefinition(handle);
        if ((definition.Attributes & FieldAttributes.Static) != 0) throw new CompilationException("Expected instance field");
        var field=Layout(owner).Fields.Single(f => f.Handle == handle);
        RememberArrayTypes(field.Type);
        return field;
    }

    internal bool IsObjectConstructor(Instruction ins)
    {
        var h = MetadataTokens.EntityHandle(ins.Operand);
        if (h.Kind != HandleKind.MemberReference || !objects) return false;
        var member = metadata.GetMemberReference((MemberReferenceHandle)h);
        bool eventArgs=member.Parent.Kind==HandleKind.TypeReference && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)member.Parent).Namespace)=="System" && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)member.Parent).Name)=="EventArgs";
        if(eventArgs && HasOwnedEventArgs())return false;
        if ((!IsSystemObject(member.Parent) && !eventArgs) || metadata.GetString(member.Name) != ".ctor") return false;
        var signature = member.DecodeMethodSignature(signatures, null);
        return signature.Header.IsInstance && signature.ReturnType == CliType.Void && signature.ParameterTypes.Length == 0;
    }

    internal MethodModel Target(Instruction ins)
    {
        if (activeMethod != null && callTargets.TryGetValue((activeMethod.Identity,ins.Offset),out var target)) return target;
        var h = MetadataTokens.EntityHandle(ins.Operand);
        if (h.Kind == HandleKind.MethodDefinition && methods.TryGetValue((MethodDefinitionHandle)h,out var direct)) return direct;
        throw new CompilationException($"Unresolved method at IL_{ins.Offset:x4}");
    }

    private MethodModel Discover(MethodDefinitionHandle h, bool root = false, GenericContext? context = null)
    {
        context ??= GenericContext.Empty;
        if (instances.TryGetValue((h,context.Key), out var known)) return known;
        if (methods.Count >= limits.MaxMethods) throw new CompilationException($"Reachable method instance budget exceeded ({limits.MaxMethods}) while discovering {FullName(h)}; adjust --max-methods explicitly");
        var identity = context.Types.Length == 0 && context.Methods.Length == 0 ? h : MetadataTokens.MethodDefinitionHandle(0x800000 + methods.Count);
        var d = metadata.GetMethodDefinition(h);
        string name = FullName(h);
        bool isStatic = (d.Attributes & MethodAttributes.Static) != 0;
        if (!isStatic && !objects) throw new CompilationException($"{name}: instance methods require experimental objects");
        // A synchronized method is compiled as a plain one. Managed code runs as one owner: what a monitor of the
        // method would admit again is that same owner, as Monitor does for lock statements.
        if (metadata.GetTypeDefinition(d.GetDeclaringType()).GetGenericParameters().Count != context.Types.Length)
            throw new CompilationException($"{name}: unbound declaring types are not supported");
        MethodSignature<CliType> signature;
        try { signature = ReadOnlySignature(d,d.DecodeSignature(signatures, context)); }
        catch (CompilationException ex) { throw new CompilationException($"{name}: {ex.Message}"); }
        if (signature.GenericParameterCount != context.Methods.Length || signature.Header.CallingConvention != SignatureCallingConvention.Default ||
            signature.ParameterTypes.Any(t => t.Kind is TypeKind.Void or TypeKind.DataHandle) || signature.ReturnType.Kind is TypeKind.DataHandle || (!objects && (signature.ParameterTypes.Any(t => t.Kind == TypeKind.Boolean) || signature.ReturnType.Kind == TypeKind.Boolean)))
            throw new CompilationException($"{name}: unsupported signature");
        bool native = (d.Attributes & MethodAttributes.PinvokeImpl) != 0;
        if ((d.ImplAttributes & MethodImplAttributes.InternalCall) != 0)
            throw new CompilationException($"{name}: nanoCLR/InternalCall dispatch is not an AOT native binding; supply an explicit DllImport adapter. AssemblyNativeVersion is metadata, not a native implementation.");
        bool marshalled = HasNativeMarshalling(d);
        if(marshalled && (!objects || !native))throw new CompilationException("NativeMarshalling requires a managed-profile DllImport");
        var arguments = isStatic ? signature.ParameterTypes.ToArray() : new[] { IsValueType(d.GetDeclaringType()) ? new CliType(TypeKind.ByRef, Element:MethodOwner(d.GetDeclaringType(),context),ReadOnly:ReadOnlyReceiver(d)) : MethodOwner(d.GetDeclaringType(),context) }.Concat(signature.ParameterTypes).ToArray();
        if (!isStatic) Layout(MethodOwner(d.GetDeclaringType(),context));
        string symbol = root ? "ha_entry" : $"ha_m_{MetadataTokens.GetRowNumber(identity)}";
        List<Instruction> instructions = [];
        CliType[] locals = [];
        int maxStack = 0;
        ExceptionRegion[] regions = [];
        if (native)
        {
            if (!isStatic || (!marshalled && (arguments.Any(t => !NativeScalar(t) && !(objects && t.Kind == TypeKind.Array && (t.Element!.IsInteger || t.Element.IsFloat)) && !(objects && t.IsByRef && NativeScalar(t.Element!))) || (signature.ReturnType != CliType.Void && !NativeScalar(signature.ReturnType)))) || (d.ImplAttributes & MethodImplAttributes.PreserveSig) == 0)
                throw new CompilationException($"{name}: native ABI requires static numeric/Void imports, numeric arrays/byrefs and PreserveSig");
            var import = d.GetImport();
            string module = metadata.GetString(metadata.GetModuleReference(import.Module).Name);
            if (module != "nilframework" || (import.Attributes & MethodImportAttributes.CallingConventionMask) != MethodImportAttributes.CallingConventionCDecl || (import.Attributes & MethodImportAttributes.SetLastError) != 0)
                throw new CompilationException($"{name}: native imports require module nilframework, Cdecl, and no SetLastError");
            symbol = metadata.GetString(import.Name);
            if (!Regex.IsMatch(symbol, "^[A-Za-z_][A-Za-z0-9_]*$") || symbol.StartsWith("ha_", StringComparison.Ordinal)) throw new CompilationException($"{name}: invalid/reserved native symbol");
            if(marshalled) {
                if((import.Attributes&MethodImportAttributes.CharSetMask)!=0 || d.GetParameters().Select(metadata.GetParameter).Any(p=>!p.GetMarshallingDescriptor().IsNil || ((p.Attributes&ParameterAttributes.In)!=0 && (p.Attributes&ParameterAttributes.Out)==0)))
                    throw new CompilationException("NativeMarshalling uses explicit UTF-8 frames; CharSet, MarshalAs and input-only annotations are not supported");
                foreach(var t in arguments.Select(t=>t.IsByRef ? t.Element! : t).Append(signature.ReturnType))RememberMarshalType(t);
            }
        }
        else if ((d.Attributes & MethodAttributes.Abstract) == 0)
        {
            if (d.RelativeVirtualAddress == 0 && (d.Attributes & MethodAttributes.Abstract) == 0) throw new CompilationException($"{name}: missing method body");
            var body = pe.GetMethodBody(d.RelativeVirtualAddress);
            if (body.ExceptionRegions.Length != 0 && !objects) throw new CompilationException($"{name}: exception regions require managed profile");
            regions = body.ExceptionRegions.ToArray();
            try
            {
                locals = body.LocalSignature.IsNil ? [] : metadata.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(signatures, context).ToArray();
                instructions = IlReader.Read(body.GetILBytes() ?? []);
            }
            catch (CompilationException ex) { throw new CompilationException($"{name}: {ex.Message}"); }
            if (locals.Length != 0 && !body.LocalVariablesInitialized) throw new CompilationException($"{name}: uninitialized locals unsupported");
            if (locals.Any(t => t.Kind is TypeKind.Void or TypeKind.DataHandle)) throw new CompilationException($"{name}: unsupported local type");
            maxStack = body.MaxStack;
            if (maxStack > 1024 || arguments.Length + locals.Length + maxStack + regions.Length > 4096) throw new CompilationException($"{name}: method exceeds prototype stack-slot limits");
        }
        var method = new MethodModel(h, name, symbol, signature, arguments, native, isStatic, metadata.GetString(d.Name) == ".ctor", instructions, locals, maxStack, regions, identity, context, marshalled);
        foreach(var type in arguments.Concat(locals).Append(signature.ReturnType)) RememberArrayTypes(type);
        foreach (var valueType in arguments.Concat(locals).Append(signature.ReturnType).Select(t => t.IsByRef ? t.Element! : t).Where(t => t.Kind == TypeKind.ValueType)) Layout(valueType);
        methods.Add(identity, method);
        instances.Add((h,context.Key),method);
        DiscoverInitializer(MethodOwner(d.GetDeclaringType(),context));
        var previousMethod = activeMethod; activeMethod = method;
        Instruction? earlier = null;
        try { foreach (var ins in instructions)
        {
            var before = earlier; earlier = ins;
            if(ins.Op==OpCodes.Readonly)ValidateReadOnlyPrefix(method,ins);
            if(objects && (ins.Op==OpCodes.Call || ins.Op==OpCodes.Callvirt) && Intrinsic(ins) is {Result.Kind:TypeKind.Array} sequenceIntrinsic) RememberArrayTypes(sequenceIntrinsic.Result);
            if (ins.Op is var op && (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj || op==OpCodes.Ldftn || op==OpCodes.Ldvirtftn) && !IsObjectConstructor(ins) && Intrinsic(ins) == null)
            {
                var resolved = ResolveConstrained(ins,method,ResolveMethod(ins,method));
                if (op == OpCodes.Call && before?.Op == OpCodes.Ldc_I4_M1) resolved = ParkTarget(resolved);
                callTargets.Add((identity,ins.Offset),resolved);
                if(op==OpCodes.Ldftn || op==OpCodes.Ldvirtftn)RememberDelegatePointer(callTargets[(identity,ins.Offset)],op==OpCodes.Ldvirtftn);
            }
            if (ins.Op == OpCodes.Ldfld || ins.Op == OpCodes.Stfld || ins.Op == OpCodes.Ldflda) Field(ins);
            if(ins.Op==OpCodes.Constrained) {
                var next=instructions.FirstOrDefault(i=>i.Offset==ins.Next);
                if(next==null || next.Op!=OpCodes.Callvirt)throw new CompilationException("constrained must immediately precede callvirt");
                if(Intrinsic(next) is { } constrainedIntrinsic && constrainedIntrinsic.Special is not ("bool_string" or "enum_string" or "nullable_instance" or "float_string" or "type_metadata_known") && !constrainedIntrinsic.Special.StartsWith("constrained_"))throw new CompilationException("Unsupported constrained intrinsic");
            }
            if (ins.Op == OpCodes.Newarr) NewArrayType(ins);
            if (ins.Op == OpCodes.Box || ins.Op == OpCodes.Unbox || ins.Op == OpCodes.Unbox_Any) RememberBox(TokenType(ins));
            if (ins.Op == OpCodes.Isinst || ins.Op == OpCodes.Castclass) { var castType=TokenType(ins); if (Boxable(castType)) RememberBox(castType); if(!castType.Definition.IsNil && castType.Kind!=TypeKind.Delegate)Layout(castType); if (castType.Kind == TypeKind.Array && !arrays.ContainsKey(castType)) arrays.Add(castType,"ha_array_"+arrays.Count); }
            if (ins.Op == OpCodes.Ldtoken) DataToken(ins);
            if (ins.Op == OpCodes.Ldstr) { if (!objects) throw new CompilationException("Strings require the object profile"); RememberLiteral(Literal(ins)); }
            if (ins.Op == OpCodes.Ldsfld && IsStringEmpty(ins)) RememberLiteral("");
            else if ((ins.Op == OpCodes.Ldsfld || ins.Op == OpCodes.Stsfld || ins.Op == OpCodes.Ldsflda) && NativeIntegerConstant(ins)==null) StaticField(ins);
        }
        } catch(CompilationException ex) {
            if(ex.HasDiscoveryContext)throw;
            throw new CompilationException($"{name}: {ex.Message}"){HasDiscoveryContext=true};
        }
        finally { activeMethod = previousMethod; }
        return method;
    }

    internal static int VariableIndex(Instruction i, string prefix) => i.Op.Name!.Length == prefix.Length + 2 && char.IsDigit(i.Op.Name[^1]) ? i.Op.Name[^1] - '0' : i.Operand;
    internal static bool LoadArg(string n) => n.StartsWith("ldarg.") || n == "ldarg";
    internal static bool LoadLocal(string n) => n.StartsWith("ldloc.") || n == "ldloc";
    internal static bool StoreLocal(string n) => n.StartsWith("stloc.") || n == "stloc";
    internal static bool StoreArg(string n) => n.StartsWith("starg.") || n == "starg";
    internal static bool Binary(string n) => n is "add" or "sub" or "mul" or "and" or "or" or "xor" or "shl" or "shr" or "shr.un" or "ceq" or "cgt" or "cgt.un" or "clt" or "clt.un";
    private bool ownsBindingResolver;
    public void Dispose() { try { if (ownsBindingResolver) bindingResolver?.Dispose(); } finally { pdbProvider?.Dispose(); pe.Dispose(); stream.Dispose(); } }
}
