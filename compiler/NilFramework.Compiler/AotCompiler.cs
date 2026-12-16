// The core of the ahead-of-time compiler. AotCompiler is one partial class spread over the files of this
// directory; this file holds the parts everything else hangs on:
//   - the state of one compilation (the opened assembly, the discovered methods and type layouts);
//   - Compile, the driver that runs the phases in order: discover the reachable methods, verify their IL,
//     close the set of generated helpers, then write the LLVM IR module;
//   - Discover, which turns one method definition into a MethodModel and scans its IL for everything it uses;
//   - Layout, which decides the fields of a concrete class or struct.
// The other files add one feature each (arrays, boxing, delegates, exceptions, marshalling, ...), usually as
// a Remember*/Discover*/Prepare* method called from here during discovery and an Emit* method called from
// Compile. LlvmEmitter.cs lowers method bodies; IlVerifier.cs types them; Signatures.cs decodes metadata types.
//
// Terms used throughout: the "object profile" (field `objects`, option --objects=) is the mode with a managed
// heap: classes, strings, arrays, exceptions. Without it only static methods over integers compile. The C
// runtime functions and the symbols the compiler generates start with "ha_".
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

namespace NilFramework.Compiler;

/// <summary>
/// Compiles one .NET assembly, starting from one entry method, to the text of an LLVM IR module. An instance
/// serves one compilation: construct it, call <see cref="Compile"/> once, then optionally ask for the debug map
/// and the interop header, and dispose it to close the input files.
/// </summary>
public sealed partial class AotCompiler : IDisposable
{
    /// <summary>The open assembly file; <see cref="pe"/> reads from it.</summary>
    private readonly FileStream stream;

    /// <summary>PE image reader: method bodies, field initial data, the debug directory.</summary>
    private readonly PEReader pe;

    /// <summary>The metadata tables of the assembly. Every handle in this class refers to these tables.</summary>
    private readonly MetadataReader metadata;

    /// <summary>Owner of the portable PDB reader; null when the assembly has no .pdb next to it.</summary>
    private readonly MetadataReaderProvider? pdbProvider;

    /// <summary>Debug metadata (sequence points, local names) from the .pdb, or null.</summary>
    private readonly MetadataReader? pdb;

    /// <summary>Decoder that turns metadata signatures and type handles into <see cref="CliType"/> values.</summary>
    private readonly Signatures signatures;

    /// <summary>
    /// Every method discovered so far, by <see cref="MethodModel.Identity"/>. This is the set the module is
    /// generated from.
    /// </summary>
    private readonly Dictionary<MethodDefinitionHandle, MethodModel> methods = [];

    /// <summary>The layouts computed so far, by concrete type.</summary>
    private readonly Dictionary<CliType, ClassLayout> layouts = [];

    /// <summary>The types whose layout is being computed right now; detects a type that contains itself.</summary>
    private readonly HashSet<CliType> layoutsInProgress = [];

    /// <summary>The exception-handling structure of each verified method, by method identity.</summary>
    private readonly Dictionary<MethodDefinitionHandle, ExceptionModel> exceptionModels = [];

    /// <summary>
    /// The LLVM debug metadata nodes of the module. The index of an entry is the node number: entry 7 is
    /// written as "!7 = ...". <c>AddDebug</c> appends to it.
    /// </summary>
    private readonly List<string> debug = [];

    /// <summary>Source file path to the number of its DIFile node, so that each file gets one node.</summary>
    private readonly Dictionary<string, int> files = [];

    /// <summary>Full path of the assembly being compiled.</summary>
    private readonly string assemblyPath;

    /// <summary>True when the object profile is enabled; see the comment at the top of the file.</summary>
    private readonly bool objects;

    /// <summary>Pointer width of the compilation target: 32 or 64.</summary>
    private readonly int pointerBits;

    /// <summary>True with --optimize: enables the analyses in ManagedOptimization.cs.</summary>
    private readonly bool optimizeManaged;

    /// <summary>Thread.Sleep(Timeout.Infinite) keeps servicing the scheduler instead of being refused.</summary>
    public bool ParkInfiniteSleep { get; init; }

    /// <summary>
    /// True with --usb-debug: the module then contains calls to ha_usb_debug_point and a table of these
    /// points with their source lines (UsbDebug.cs).
    /// </summary>
    private readonly bool usbDebug;

    /// <summary>The discovery budgets of this compilation.</summary>
    private readonly CompilationLimits limits;

    // Numbers of three debug metadata nodes that many other nodes refer to: the compile unit, and the basic
    // types used to describe Int32 values and managed references. Compile creates them.
    private int unit,
        intType,
        referenceType;

    /// <summary>The LLVM integer type that is as wide as a pointer on the target.</summary>
    private string SizeType => pointerBits == 32 ? "i32" : "i64";

    /// <summary>True when the object profile is enabled; for the verifier and the helper classes.</summary>
    internal bool Objects => objects;

    /// <summary>
    /// Opens the assembly and, when present, its portable PDB. Nothing is compiled yet.
    /// </summary>
    /// <param name="path">The assembly to compile: an implementation assembly, not a reference assembly.</param>
    /// <param name="experimentalObjects">Enables the object profile.</param>
    /// <param name="pointerBits">Pointer width of the target, 32 or 64.</param>
    /// <param name="optimizeManaged">Enables the optimizations of managed code (--optimize).</param>
    /// <param name="usbDebug">
    /// Adds support for the USB debugger. Requires the object profile, 32-bit pointers and no optimization.
    /// </param>
    /// <param name="limits">Discovery budgets; the defaults of <see cref="CompilationLimits"/> when null.</param>
    /// <param name="methodResolver">
    /// The resolver that binds method and field references to definitions. The caller keeps ownership. When
    /// null, <see cref="Compile"/> creates the default resolver, and this instance disposes it.
    /// </param>
    /// <param name="resolverMode">Which resolver decides; see ResolverBridge.cs.</param>
    /// <exception cref="CompilationException">An argument combination or the input assembly is refused.</exception>
    public AotCompiler(
        string path,
        bool experimentalObjects = false,
        int pointerBits = 32,
        bool optimizeManaged = false,
        bool usbDebug = false,
        CompilationLimits? limits = null,
        IMethodBindingResolver? methodResolver = null,
        MethodResolverMode resolverMode = MethodResolverMode.DotNet
    )
    {
        if (pointerBits is not (32 or 64))
            throw new CompilationException("Pointer size must be 32 or 64");
        this.pointerBits = pointerBits;
        objects = experimentalObjects;
        this.optimizeManaged = optimizeManaged;
        if (usbDebug && (!experimentalObjects || pointerBits != 32 || optimizeManaged))
            throw new CompilationException("USB debug requires the unoptimized ARM32 managed profile");
        this.usbDebug = usbDebug;
        this.limits = limits ?? new CompilationLimits();
        this.limits.Validate();
        // Refused here: a value outside the enum, and Legacy mode combined with a supplied resolver.
        if (!Enum.IsDefined(resolverMode) || (resolverMode == MethodResolverMode.Legacy && methodResolver != null))
            throw new CompilationException("Non-legacy resolver mode requires an explicit host resolver");
        // bindingResolver and this.resolverMode are fields declared in ResolverBridge.cs.
        bindingResolver = methodResolver;
        this.resolverMode = resolverMode;
        signatures = new Signatures(objects, this.limits.MaxGenericTypes, pointerBits);
        assemblyPath = Path.GetFullPath(path);
        AssemblyLinker.RequireImplementation(assemblyPath);
        stream = File.OpenRead(assemblyPath);
        pe = new PEReader(stream);
        metadata = pe.GetMetadataReader();
        // A .pdb next to the assembly is used for debug information, but only when it was built together
        // with the assembly: the PDB id must equal the GUID and stamp of a CodeView entry in the assembly's
        // debug directory.
        string pdbPath = Path.ChangeExtension(assemblyPath, ".pdb");
        if (File.Exists(pdbPath))
        {
            pdbProvider = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(pdbPath));
            pdb = pdbProvider.GetMetadataReader();
            var pdbId = new BlobContentId(pdb.DebugMetadataHeader!.Id);
            if (
                !pe.ReadDebugDirectory()
                    .Any(debugEntry =>
                        debugEntry.Type == DebugDirectoryEntryType.CodeView
                        && pe.ReadCodeViewDebugDirectoryData(debugEntry).Guid == pdbId.Guid
                        && debugEntry.Stamp == pdbId.Stamp
                    )
            )
                throw new CompilationException("Portable PDB does not match the input assembly");
        }
    }

    // LLVM IR and its sidecars are build inputs: they must be byte-identical on
    // every host. Number formatting never follows the user's culture.
    /// <summary>
    /// Runs <paramref name="action"/> with the invariant culture as the current culture of this thread and
    /// restores the previous culture afterwards. The public entry points that produce text go through it.
    /// </summary>
    private static T Invariant<T>(Func<T> action)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            return action();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    /// <summary>
    /// Compiles the program that starts at <paramref name="entry"/> and returns the LLVM IR module as text.
    /// May be called once per instance.
    /// </summary>
    /// <param name="entry">
    /// The entry method as Namespace.Type.Method. Exactly one method of the assembly must have this name
    /// (overloads make it ambiguous), and it must be static and have an IL body.
    /// </param>
    /// <exception cref="CompilationException">The program uses something outside the supported profile.</exception>
    public string Compile(string entry) => Invariant(() => CompileInvariant(entry));

    /// <summary>
    /// The body of <see cref="Compile"/>. The phases, in order: set up the resolver; discover the methods
    /// reachable from the entry; verify bodies and extend the set of methods and helpers until nothing is
    /// added; run the optimization analyses; emit declarations, method bodies, generated helpers and debug
    /// metadata into one string.
    /// </summary>
    private string CompileInvariant(string entry)
    {
        // Phase 1: the resolver. Unless Legacy mode asks for the built-in lookup alone, a resolver is needed;
        // when the caller supplied none, create the default one and remember to dispose it.
        if (bindingResolver == null && resolverMode != MethodResolverMode.Legacy)
        {
            try
            {
                bindingResolver = MethodResolverPlugin.CreateDefault(assemblyPath, limits);
                ownsBindingResolver = true;
            }
            catch (Exception ex)
            {
                throw new CompilationException("Cannot initialize default .NET resolver: " + ex.Message);
            }
        }
        if (methods.Count != 0)
            throw new CompilationException("Use one compiler instance per compilation");
        // Phase 2: discovery from the roots. Discover is recursive: scanning the entry's IL discovers the
        // methods it calls, and so on, so after this call most of the program is known.
        var roots = metadata.MethodDefinitions.Where(methodHandle => FullName(methodHandle) == entry).ToArray();
        if (roots.Length != 1)
            throw new CompilationException($"Entry '{entry}' must identify exactly one method");
        var root = Discover(roots[0], true);
        if (root.Native || !root.IsStatic)
            throw new CompilationException("Entry must be a static managed method");
        // Methods marked with NativeExportAttribute are further roots: they are exported under a C name.
        // DiscoverDispatch then finds, for each discovered virtual or interface method, the implementation
        // in every concrete type known so far, and discovers those implementations.
        DiscoverMarshalExports();
        DiscoverDispatch();
        // Phase 3: verification, repeated to a fixed point.
        // verified: the stack types of each method body verified so far, by method identity.
        // previousArrays, previousRuntimeTypes: sizes of two tables at the start of a round, to see growth.
        var verified = new Dictionary<MethodDefinitionHandle, VerifiedBody>();
        int previousArrays,
            previousRuntimeTypes;
        // Typed copy sites determine the needed conversion pairs. Verify each
        // newly reachable body once, then close helper/dispatch reachability.
        do
        {
            previousArrays = arrays.Count;
            previousRuntimeTypes = runtimeTypes.Count;
            // Verify every method that has a body (not native, not abstract) and is not verified yet. The
            // list is copied first because verifying a body can itself discover methods.
            foreach (
                var method in methods
                    .Values.Where(method =>
                        !method.Native && !IsAbstract(method) && !verified.ContainsKey(method.Identity)
                    )
                    .ToArray()
            )
            {
                try
                {
                    // activeMethod (declared in Generics.cs) is the method whose IL is being looked at. The
                    // token-resolving helpers use it for the generic context and for the per-call-site target
                    // table, so it must be set before any instruction of the method is examined.
                    activeMethod = method;
                    exceptionModels.Add(method.Identity, new ExceptionModel(this, method));
                    verified.Add(
                        method.Identity,
                        new IlVerifier(this, method, exceptionModels[method.Identity]).Verify()
                    );
                }
                catch (CompilationException ex)
                {
                    throw new CompilationException($"{method.Name}: {ex.Message}");
                }
            }
            // The bodies verified in this round have added array types, copy sites, boxed types and classes.
            // Each step below brings one generated table or helper family up to date with them, and may
            // discover further methods (helper instantiations, overrides), which the next round verifies.
            DiscoverArrayCopies();
            DiscoverDispatch();
            PrepareDelegatePointers();
            PrepareArraySafety();
            DiscoverArrayValues();
            DiscoverArrayAssignments();
            DiscoverObjectTypes();
            DiscoverRuntimeEnumMetadata();
            // Once every method is verified, and only then, set up array creation from a run-time type
            // (TypeMetadata.NewArray). It adds array types, which is why the loop condition also watches the
            // array and run-time type tables when the program uses that feature.
            if (
                !methods.Values.Any(method =>
                    !method.Native && !IsAbstract(method) && !verified.ContainsKey(method.Identity)
                )
            )
                PrepareRuntimeArrayCreation();
        } while (
            methods.Values.Any(method =>
                !method.Native && !IsAbstract(method) && !verified.ContainsKey(method.Identity)
            )
            || runtimeArrayCreation && (arrays.Count != previousArrays || runtimeTypes.Count != previousRuntimeTypes)
        );
        // Phase 4: optimization analyses over the complete program. Both do nothing without --optimize.
        // AnalyzeBorrowedRoots and AnalyzeFrameless find methods that need no garbage-collector root frame of
        // their own. AnalyzeFrameless is run twice.
        AnalyzeBorrowedRoots(verified);
        AnalyzeFrameless(verified);
        AnalyzeFrameless(verified);
        // The entry is called from C with the C calling convention, so in the object profile its parameters
        // and result must be scalars or object references, not structs or managed pointers.
        if (
            objects
            && (
                root
                    .Arguments.Append(root.Signature.ReturnType)
                    .Any(type => type.IsByRef || type.Kind == TypeKind.ValueType)
            )
        )
            throw new CompilationException(
                "Native entry requires scalar/reference results and parameters; aggregate/byref exports require an explicit C ABI adapter. Use a managed wrapper entry."
            );
        // Phase 5: emission. Start with the debug metadata nodes everything else refers to: the file node of
        // the assembly, the compile unit and two basic types. (Debug nodes are collected in `debug` and
        // written at the very end; AddDebug returns the number of the node it adds.)
        int file = FileDebug(assemblyPath);
        unit = AddDebug(
            $"distinct !DICompileUnit(language: DW_LANG_C_plus_plus, file: !{file}, producer: \"NilFramework\", isOptimized: {optimizeManaged.ToString().ToLowerInvariant()}, runtimeVersion: 0, emissionKind: FullDebug)"
        );
        intType = AddDebug("!DIBasicType(name: \"int\", size: 32, encoding: DW_ATE_signed)");
        referenceType = AddDebug(
            $"!DIBasicType(name: \"managed reference\", size: {pointerBits}, encoding: DW_ATE_address)"
        );
        var output = new StringBuilder(
            "; NilFramework - target selected by clang; object profile requires matching pointer width\n"
        );
        output.AppendLine("declare void @llvm.dbg.declare(metadata, metadata, metadata)");
        // Declarations of the C runtime (types and functions named ha_*), the LLVM struct types and type
        // descriptors of the laid-out classes, and the storage and initializers of static fields.
        if (objects)
        {
            EmitRuntimeDeclarations(output);
            EmitStatics(output);
        }
        EmitMarshallingTypes(output);
        // One `declare` per imported C symbol. Several DllImport methods may name the same symbol; they must
        // then agree, since LLVM allows one declaration per symbol.
        foreach (var group in methods.Values.Where(method => method.Native).GroupBy(method => method.Symbol))
        {
            // For marshalled imports compare the managed signatures (as text), since the C declaration is
            // derived from them.
            if (
                group.Any(method => method.Marshalled)
                && group
                    .Select(method =>
                        method.Marshalled
                        + ":"
                        + method.Signature.ReturnType
                        + ":"
                        + string.Join(",", method.Arguments.Select(argument => argument.ToString()))
                    )
                    .Distinct()
                    .Count() != 1
            )
                throw new CompilationException($"Conflicting marshalled signatures for '{group.Key}'");
            // A plain import is declared with its arguments as they are passed: scalars by value, and a
            // pointer for an array or byref argument (NativeType).
            var declarations = group
                .Select(method =>
                    method.Marshalled
                        ? MarshalDeclaration(method)
                        : $"declare {method.Signature.ReturnType.Llvm} @{method.Symbol}({string.Join(", ", method.Arguments.Select(NativeType))})"
                )
                .Distinct()
                .ToArray();
            if (declarations.Length != 1)
                throw new CompilationException($"Conflicting imports for '{group.Key}'");
            output.AppendLine(declarations[0]);
        }
        // One LLVM function per method with a body.
        foreach (var method in methods.Values.Where(method => !method.Native && !IsAbstract(method)))
        {
            activeMethod = method;
            EmitMethod(output, method, verified[method.Identity]);
        }
        // Exception support of each method: every filter expression (the `when` clause of a catch) becomes a
        // function of its own, emitted by EmitMethod with the filter handler as the last argument, and a
        // method with protected regions gets the function that finds the handler for a thrown exception.
        if (objects)
            foreach (var method in methods.Values.Where(method => !method.Native && !IsAbstract(method)))
            {
                activeMethod = method;
                foreach (var filter in exceptionModels[method.Identity].Handlers.Where(handler => handler.Filter))
                    EmitMethod(output, method, verified[method.Identity], filter);
                if (method.Regions.Length != 0)
                    EmitExceptionSearch(output, method, exceptionModels[method.Identity]);
            }
        // The generated helpers and tables. Each Emit* method belongs to one feature and is defined in
        // another part of this class, next to the code that collected its input during discovery. The first
        // group exists in the object profile only.
        if (objects)
        {
            EmitDispatch(output);
            EmitDisposers(output);
            EmitArraySafety(output);
            EmitArrayCopies(output);
            EmitArrayClear(output);
            EmitArrayValues(output);
            EmitInterfaceTests(output);
            EmitObjectEquality(output);
            EmitEnumStrings(output);
            EmitObjectEnumComparison(output);
        }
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
        // Module-level debug metadata: the compile unit list, the module flags LLVM requires for debug
        // information (DWARF version 4, debug info version 3), and finally every collected node, numbered by
        // its position in `debug`. Nothing may call AddDebug after this loop has started.
        output.AppendLine($"!llvm.dbg.cu = !{{!{unit}}}");
        int dwarf = AddDebug("!{i32 2, !\"Dwarf Version\", i32 4}");
        int version = AddDebug("!{i32 2, !\"Debug Info Version\", i32 3}");
        output.AppendLine($"!llvm.module.flags = !{{!{dwarf}, !{version}}}");
        for (int i = 0; i < debug.Count; i++)
            output.AppendLine($"!{i} = {debug[i]}");
        return output.ToString();
    }

    /// <summary>
    /// Namespace.Type.Method of a method definition, without a signature. This is the form of the entry name
    /// on the command line and of <see cref="MethodModel.Name"/>.
    /// </summary>
    private string FullName(MethodDefinitionHandle methodHandle)
    {
        var definition = metadata.GetMethodDefinition(methodHandle);
        return TypeName(definition.GetDeclaringType()) + "." + metadata.GetString(definition.Name);
    }

    /// <summary>
    /// Namespace.Name of a type definition. For a nested type only its own name is returned, because the
    /// metadata row of a nested type has no namespace and the enclosing type is not consulted.
    /// </summary>
    private string TypeName(TypeDefinitionHandle typeHandle)
    {
        var definition = metadata.GetTypeDefinition(typeHandle);
        string namespaceName = metadata.GetString(definition.Namespace);
        return (namespaceName.Length == 0 ? "" : namespaceName + ".") + metadata.GetString(definition.Name);
    }

    /// <summary>True when the handle is a reference to System.Object in another assembly.</summary>
    private bool IsSystemObject(EntityHandle handle) =>
        handle.Kind == HandleKind.TypeReference
        && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)handle).Namespace) == "System"
        && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)handle).Name) == "Object";

    /// <summary>The layout of a type definition that is not generic.</summary>
    internal ClassLayout Layout(TypeDefinitionHandle typeHandle) => Layout(DefinedType(typeHandle));

    /// <summary>
    /// Returns the layout of a concrete class, interface or struct, computing it on first use. Computing a
    /// layout also lays out the base class and every struct-typed field, and checks that the type stays within
    /// the supported profile.
    /// </summary>
    /// <param name="concrete">
    /// A type defined in the compiled assembly, with all generic arguments supplied. Object profile only.
    /// </param>
    /// <exception cref="CompilationException">
    /// The type is open, has explicit or sequential class layout, declares a finalizer, has a field of an
    /// unsupported type, or contains itself by value.
    /// </exception>
    internal ClassLayout Layout(CliType concrete)
    {
        var typeHandle = concrete.Definition;
        if (!objects || typeHandle.IsNil)
            throw new CompilationException("Concrete class layout requires the experimental object profile");
        // A layout that is requested while it is being computed: a struct that has itself as a field, directly
        // or through other structs, or a class in its own base chain. The test comes before the cache lookup
        // because the unfinished layout is already in `layouts`.
        if (layoutsInProgress.Contains(concrete))
            throw new CompilationException("Recursive value/base type layout is not supported");
        if (layouts.TryGetValue(concrete, out var existing))
            return existing;
        var type = metadata.GetTypeDefinition(typeHandle);
        // The number of generic arguments must match the definition (a closed type), and a class must have
        // automatic layout; a struct may also be sequential or explicit as far as this check goes.
        if (
            type.GetGenericParameters().Count != (concrete.GenericArguments?.Length ?? 0)
            || (!IsValueType(typeHandle) && (type.Attributes & TypeAttributes.LayoutMask) != TypeAttributes.AutoLayout)
        )
            throw new CompilationException(
                $"{TypeName(typeHandle)}: only closed auto-layout classes and supported value types are allowed"
            );
        // Any method named Finalize counts as a finalizer here.
        foreach (var methodHandle in type.GetMethods())
            if (metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Finalize")
                throw new CompilationException($"{TypeName(typeHandle)}: finalizers are not supported");
        // The layout is registered before it is filled; layoutsInProgress marks it as unfinished until this
        // method returns or throws.
        var layout = new ClassLayout(concrete, TypeName(typeHandle));
        layouts.Add(concrete, layout);
        layoutsInProgress.Add(concrete);
        try
        {
            layout.Interface = IsInterface(typeHandle);
            layout.ValueType = IsValueType(typeHandle);
            // The base class is laid out first when it is itself defined in the assembly. Built-in bases
            // (System.Object, the built-in exceptions) have a nil definition and a layout fixed by the runtime.
            layout.Base = Parent(concrete);
            if (layout.Base is { Definition.IsNil: false } baseType)
                Layout(baseType);
            // An exception class of the program: keep the text of its default message as a string literal,
            // and refuse an override of the Message or ParamName getter that the runtime implements.
            if (Accepts(CliType.Exception, concrete))
                RememberLiteral(ExceptionTypeMessage(concrete));
            if (Accepts(CliType.Exception, concrete))
                foreach (var methodHandle in type.GetMethods())
                {
                    // A method that is virtual without NewSlot overrides a method of a base class.
                    var methodDefinition = metadata.GetMethodDefinition(methodHandle);
                    if (
                        (methodDefinition.Attributes & MethodAttributes.Virtual) != 0
                        && (methodDefinition.Attributes & MethodAttributes.NewSlot) == 0
                        && metadata.GetString(methodDefinition.Name) is "get_Message" or "get_ParamName"
                    )
                        throw new CompilationException("Overriding built-in exception properties is not yet supported");
                }
            // The instance fields, in metadata order. Static fields have their own storage
            // (StaticInitialization.cs).
            foreach (var fieldHandle in type.GetFields())
            {
                var field = metadata.GetFieldDefinition(fieldHandle);
                if ((field.Attributes & FieldAttributes.Static) != 0)
                    continue;
                // Decode the field type with the generic arguments of this instantiation in place of the
                // type's generic parameters.
                var fieldType = field.DecodeSignature(signatures, TypeContext(concrete));
                if (fieldType.Kind is TypeKind.Void or TypeKind.DataHandle or TypeKind.ByRef)
                    throw new CompilationException("Unsupported field type");
                // A ref struct (IsByRefLikeAttribute) may be a field of another ref struct only.
                if (IsByRefLike(fieldType) && !IsByRefLike(concrete))
                    throw new CompilationException("Ref-like field requires a ref-like value owner");
                // A struct field is stored inline, so its layout is needed now. A field that refers to a
                // class is a pointer and needs no layout of that class here.
                if (fieldType.Kind == TypeKind.ValueType)
                    Layout(fieldType);
                // The fourth argument is the index of the field in the LLVM struct. Member 0 of a class is
                // its base part, so the fields of a class start at 1; a struct has no base part.
                layout.Fields.Add(
                    new(
                        fieldHandle,
                        metadata.GetString(field.Name),
                        fieldType,
                        layout.Fields.Count + (layout.ValueType ? 0 : 1),
                        layout
                    )
                );
            }
            return layout;
        }
        finally
        {
            layoutsInProgress.Remove(concrete);
        }
    }

    /// <summary>
    /// The instance field that an ldfld, stfld or ldflda instruction of the active method names. The owner
    /// type is laid out if it was not yet, and an array type of the field is registered.
    /// </summary>
    /// <exception cref="CompilationException">The token names a static field or cannot be resolved.</exception>
    internal FieldModel Field(Instruction instruction)
    {
        var (handle, owner) = ResolveField(instruction);
        var definition = metadata.GetFieldDefinition(handle);
        if ((definition.Attributes & FieldAttributes.Static) != 0)
            throw new CompilationException("Expected instance field");
        var field = Layout(owner).Fields.Single(candidate => candidate.Handle == handle);
        RememberArrayTypes(field.Type);
        return field;
    }

    /// <summary>
    /// True when a call instruction targets the parameterless constructor of System.Object, which every
    /// constructor chain ends in. There is no such method to compile; verifier and emitter treat the call as
    /// an operation that takes the receiver off the stack. The constructor of System.EventArgs is treated
    /// alike, unless the compiled assembly defines a System.EventArgs class of its own.
    /// </summary>
    internal bool IsObjectConstructor(Instruction instruction)
    {
        // A constructor of a type from another assembly is always a MemberRef.
        var targetHandle = MetadataTokens.EntityHandle(instruction.Operand);
        if (targetHandle.Kind != HandleKind.MemberReference || !objects)
            return false;
        var member = metadata.GetMemberReference((MemberReferenceHandle)targetHandle);
        // True when the member belongs to a referenced type named System.EventArgs.
        bool eventArgs =
            member.Parent.Kind == HandleKind.TypeReference
            && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)member.Parent).Namespace) == "System"
            && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)member.Parent).Name) == "EventArgs";
        if (eventArgs && HasOwnedEventArgs())
            return false;
        if ((!IsSystemObject(member.Parent) && !eventArgs) || metadata.GetString(member.Name) != ".ctor")
            return false;
        var signature = member.DecodeMethodSignature(signatures, null);
        return signature.Header.IsInstance
            && signature.ReturnType == CliType.Void
            && signature.ParameterTypes.Length == 0;
    }

    /// <summary>
    /// The method that a call, callvirt, newobj, ldftn or ldvirtftn instruction of the active method refers
    /// to, as resolved during discovery.
    /// </summary>
    /// <param name="instruction">An instruction of <c>activeMethod</c>; the lookup is by its offset.</param>
    /// <exception cref="CompilationException">Discovery recorded no target for the instruction.</exception>
    internal MethodModel Target(Instruction instruction)
    {
        // The per-call-site table, filled by Discover, has the final answer: the token resolved in the
        // generic context of the caller, with a constrained. prefix and other redirections applied.
        if (
            activeMethod != null
            && callTargets.TryGetValue((activeMethod.Identity, instruction.Offset), out var target)
        )
            return target;
        // Otherwise accept a token that directly names an already discovered, non-generic method definition.
        var targetHandle = MetadataTokens.EntityHandle(instruction.Operand);
        if (
            targetHandle.Kind == HandleKind.MethodDefinition
            && methods.TryGetValue((MethodDefinitionHandle)targetHandle, out var direct)
        )
            return direct;
        throw new CompilationException($"Unresolved method at IL_{instruction.Offset:x4}");
    }

    /// <summary>
    /// Makes a method part of the program. Reads its signature and body from metadata, checks them against
    /// the supported profile, records a <see cref="MethodModel"/>, and then scans the IL once for everything
    /// the method refers to: call targets (discovered recursively), fields, array and boxed types, casts,
    /// literals and static fields. Each of these is registered with the part of the compiler that later
    /// generates code or data for it.
    /// </summary>
    /// <param name="methodHandle">The method definition.</param>
    /// <param name="root">True for the entry method, which gets the fixed symbol ha_entry.</param>
    /// <param name="context">
    /// The generic arguments to instantiate the method with: those of its declaring type and its own. Null
    /// means none.
    /// </param>
    /// <returns>
    /// The record of this method and context. The same definition with the same arguments yields the same
    /// record; discovery happens once.
    /// </returns>
    /// <exception cref="CompilationException">
    /// The method or something it uses is unsupported, or the method budget is exhausted. The message starts
    /// with the name of the method in which the problem was found.
    /// </exception>
    private MethodModel Discover(MethodDefinitionHandle methodHandle, bool root = false, GenericContext? context = null)
    {
        context ??= GenericContext.Empty;
        // Already discovered with these generic arguments. This lookup also ends recursion: the record is
        // registered before the IL scan below, so a method that calls itself finds itself here.
        if (instances.TryGetValue((methodHandle, context.Key), out var known))
            return known;
        if (methods.Count >= limits.MaxMethods)
            throw new CompilationException(
                $"Reachable method instance budget exceeded ({limits.MaxMethods}) while discovering {FullName(methodHandle)}; adjust --max-methods explicitly"
            );
        // identity: the key of this record in `methods`. A method without generic arguments keeps its own
        // handle. An instantiation cannot (several records share one definition), so it gets a made-up
        // handle: row 0x800000 plus the number of methods discovered so far.
        var identity =
            context.Types.Length == 0 && context.Methods.Length == 0
                ? methodHandle
                : MetadataTokens.MethodDefinitionHandle(0x800000 + methods.Count);
        var definition = metadata.GetMethodDefinition(methodHandle);
        string name = FullName(methodHandle);
        bool isStatic = (definition.Attributes & MethodAttributes.Static) != 0;
        if (!isStatic && !objects)
            throw new CompilationException($"{name}: instance methods require experimental objects");
        // A synchronized method is compiled as a plain one. Managed code runs as one owner: what a monitor of the
        // method would admit again is that same owner, as Monitor does for lock statements.
        // The context must supply an argument for every generic parameter of the declaring type.
        if (
            metadata.GetTypeDefinition(definition.GetDeclaringType()).GetGenericParameters().Count
            != context.Types.Length
        )
            throw new CompilationException($"{name}: unbound declaring types are not supported");
        // Decode the signature with the generic arguments substituted. ReadOnlySignature then marks the byref
        // parameters and the byref result that the source declared `in` or `ref readonly` (they carry
        // IsReadOnlyAttribute or RequiresLocationAttribute) as read-only.
        MethodSignature<CliType> signature;
        try
        {
            signature = ReadOnlySignature(definition, definition.DecodeSignature(signatures, context));
        }
        catch (CompilationException ex)
        {
            throw new CompilationException($"{name}: {ex.Message}");
        }
        // Signature rules: every generic method parameter has an argument; the default managed calling
        // convention (no varargs); no Void or RuntimeFieldHandle parameter and no RuntimeFieldHandle result;
        // and, without the object profile, no Boolean in the signature.
        if (
            signature.GenericParameterCount != context.Methods.Length
            || signature.Header.CallingConvention != SignatureCallingConvention.Default
            || signature.ParameterTypes.Any(parameter => parameter.Kind is TypeKind.Void or TypeKind.DataHandle)
            || signature.ReturnType.Kind is TypeKind.DataHandle
            || (
                !objects
                && (
                    signature.ParameterTypes.Any(parameter => parameter.Kind == TypeKind.Boolean)
                    || signature.ReturnType.Kind == TypeKind.Boolean
                )
            )
        )
            throw new CompilationException($"{name}: unsupported signature");
        // native: a DllImport (P/Invoke) method, implemented in C. A method marked InternalCall has no body
        // either, but nothing here could supply its implementation, so it is refused.
        bool native = (definition.Attributes & MethodAttributes.PinvokeImpl) != 0;
        if ((definition.ImplAttributes & MethodImplAttributes.InternalCall) != 0)
            throw new CompilationException(
                $"{name}: nanoCLR/InternalCall dispatch is not an AOT native binding; supply an explicit DllImport adapter. AssemblyNativeVersion is metadata, not a native implementation."
            );
        // marshalled: the method carries NilFramework.Interop.NativeMarshallingAttribute, which asks for
        // generated argument conversion (Marshalling.cs) instead of the plain scalar ABI checked below.
        bool marshalled = HasNativeMarshalling(definition);
        if (marshalled && (!objects || !native))
            throw new CompilationException("NativeMarshalling requires a managed-profile DllImport");
        // arguments: the types ldarg indexes. An instance method gets its receiver as argument 0: a reference
        // to the declaring class, or for a struct method a managed pointer to the struct, which is read-only
        // when the method or the struct is declared readonly.
        var arguments = isStatic
            ? signature.ParameterTypes.ToArray()
            : new[]
            {
                IsValueType(definition.GetDeclaringType())
                    ? new CliType(
                        TypeKind.ByRef,
                        Element: MethodOwner(definition.GetDeclaringType(), context),
                        ReadOnly: ReadOnlyReceiver(definition)
                    )
                    : MethodOwner(definition.GetDeclaringType(), context),
            }
                .Concat(signature.ParameterTypes)
                .ToArray();
        if (!isStatic)
            Layout(MethodOwner(definition.GetDeclaringType(), context));
        // symbol: the LLVM function name. For a native method it is replaced below by the imported C name.
        string symbol = root ? "ha_entry" : $"ha_m_{MetadataTokens.GetRowNumber(identity)}";
        // The body. These stay empty for a native or an abstract method.
        List<Instruction> instructions = [];
        CliType[] locals = [];
        int maxStack = 0;
        ExceptionRegion[] regions = [];
        // Case 1: a DllImport method.
        if (native)
        {
            // The plain native ABI: a static method declared with PreserveSig. Unless the method is
            // marshalled, each argument is a native scalar (a 32- or 64-bit or native integer, or a float),
            // or, in the object profile, an array of integers or floats or a byref to a native scalar; the
            // result is Void or a native scalar.
            if (
                !isStatic
                || (
                    !marshalled
                    && (
                        arguments.Any(argument =>
                            !NativeScalar(argument)
                            && !(
                                objects
                                && argument.Kind == TypeKind.Array
                                && (argument.Element!.IsInteger || argument.Element.IsFloat)
                            )
                            && !(objects && argument.IsByRef && NativeScalar(argument.Element!))
                        ) || (signature.ReturnType != CliType.Void && !NativeScalar(signature.ReturnType))
                    )
                )
                || (definition.ImplAttributes & MethodImplAttributes.PreserveSig) == 0
            )
                throw new CompilationException(
                    $"{name}: native ABI requires static numeric/Void imports, numeric arrays/byrefs and PreserveSig"
                );
            // The DllImport data: the library name must be the fixed name "nilframework" (the functions are
            // linked statically into the firmware, no library is loaded), the calling convention Cdecl.
            var import = definition.GetImport();
            string module = metadata.GetString(metadata.GetModuleReference(import.Module).Name);
            if (
                module != "nilframework"
                || (import.Attributes & MethodImportAttributes.CallingConventionMask)
                    != MethodImportAttributes.CallingConventionCDecl
                || (import.Attributes & MethodImportAttributes.SetLastError) != 0
            )
                throw new CompilationException(
                    $"{name}: native imports require module nilframework, Cdecl, and no SetLastError"
                );
            // The entry point name becomes the symbol and is written into the LLVM text unquoted, so it must
            // be a C identifier. The prefix ha_ belongs to the runtime and to generated code.
            symbol = metadata.GetString(import.Name);
            if (
                !Regex.IsMatch(symbol, "^[A-Za-z_][A-Za-z0-9_]*$") || symbol.StartsWith("ha_", StringComparison.Ordinal)
            )
                throw new CompilationException($"{name}: invalid/reserved native symbol");
            if (marshalled)
            {
                // A marshalled import takes no further marshalling directions: no CharSet on the DllImport,
                // no MarshalAs on a parameter, and no parameter marked [In] without [Out].
                if (
                    (import.Attributes & MethodImportAttributes.CharSetMask) != 0
                    || definition
                        .GetParameters()
                        .Select(metadata.GetParameter)
                        .Any(parameter =>
                            !parameter.GetMarshallingDescriptor().IsNil
                            || (
                                (parameter.Attributes & ParameterAttributes.In) != 0
                                && (parameter.Attributes & ParameterAttributes.Out) == 0
                            )
                        )
                )
                    throw new CompilationException(
                        "NativeMarshalling uses explicit UTF-8 frames; CharSet, MarshalAs and input-only annotations are not supported"
                    );
                // Register every type that crosses the boundary (for a byref, the type pointed to), so that
                // its wire representation is checked and generated.
                foreach (
                    var marshalledType in arguments
                        .Select(argument => argument.IsByRef ? argument.Element! : argument)
                        .Append(signature.ReturnType)
                )
                    RememberMarshalType(marshalledType);
            }
        }
        // Case 2: a method with an IL body. (Case 3, an abstract method, has nothing to read.)
        else if ((definition.Attributes & MethodAttributes.Abstract) == 0)
        {
            // An RVA of zero means the method has no body in this image.
            if (definition.RelativeVirtualAddress == 0 && (definition.Attributes & MethodAttributes.Abstract) == 0)
                throw new CompilationException($"{name}: missing method body");
            var body = pe.GetMethodBody(definition.RelativeVirtualAddress);
            if (body.ExceptionRegions.Length != 0 && !objects)
                throw new CompilationException($"{name}: exception regions require managed profile");
            regions = body.ExceptionRegions.ToArray();
            try
            {
                locals = body.LocalSignature.IsNil
                    ? []
                    : metadata
                        .GetStandaloneSignature(body.LocalSignature)
                        .DecodeLocalSignature(signatures, context)
                        .ToArray();
                instructions = IlReader.Read(body.GetILBytes() ?? []);
            }
            catch (CompilationException ex)
            {
                throw new CompilationException($"{name}: {ex.Message}");
            }
            // A method with locals must have the "init locals" flag in its header; a body compiled without it
            // (SkipLocalsInit) is not accepted.
            if (locals.Length != 0 && !body.LocalVariablesInitialized)
                throw new CompilationException($"{name}: uninitialized locals unsupported");
            if (locals.Any(local => local.Kind is TypeKind.Void or TypeKind.DataHandle))
                throw new CompilationException($"{name}: unsupported local type");
            // Fixed size limits: at most 1024 evaluation-stack positions, and at most 4096 for the sum of
            // arguments, locals, stack positions and exception regions, each of which gets a slot in the
            // frame the emitter lays out.
            maxStack = body.MaxStack;
            if (maxStack > 1024 || arguments.Length + locals.Length + maxStack + regions.Length > 4096)
                throw new CompilationException($"{name}: method exceeds prototype stack-slot limits");
        }
        var method = new MethodModel(
            methodHandle,
            name,
            symbol,
            signature,
            arguments,
            native,
            isStatic,
            metadata.GetString(definition.Name) == ".ctor",
            instructions,
            locals,
            maxStack,
            regions,
            identity,
            context,
            marshalled
        );
        // Every array type in the signature and the locals needs a type descriptor, and every struct type
        // there (directly or behind a byref) a layout.
        foreach (var type in arguments.Concat(locals).Append(signature.ReturnType))
            RememberArrayTypes(type);
        foreach (
            var valueType in arguments
                .Concat(locals)
                .Append(signature.ReturnType)
                .Select(type => type.IsByRef ? type.Element! : type)
                .Where(type => type.Kind == TypeKind.ValueType)
        )
            Layout(valueType);
        // Register the method under both keys before scanning its IL: `methods` by identity, and `instances`
        // by definition and generic arguments, which is what the lookup at the top of this method uses.
        methods.Add(identity, method);
        instances.Add((methodHandle, context.Key), method);
        // A declaring class with a static constructor gets its static storage set up, which discovers the
        // static constructor as well.
        DiscoverInitializer(MethodOwner(definition.GetDeclaringType(), context));
        // The IL scan. It runs with this method as the active method, because the token-resolving helpers
        // read the generic context from there; the previous one is restored at the end, since this call may
        // be nested in the scan of a caller.
        var previousMethod = activeMethod;
        activeMethod = method;
        Instruction? lastInstruction = null;
        try
        {
            foreach (var instruction in instructions)
            {
                var precedingInstruction = lastInstruction;
                lastInstruction = instruction;
                // readonly. must stand directly before ldelema, with no branch target in between.
                if (instruction.Op == OpCodes.Readonly)
                    ValidateReadOnlyPrefix(method, instruction);
                // A call the compiler implements itself (an intrinsic) and that returns an array: register
                // the array type.
                if (
                    objects
                    && (instruction.Op == OpCodes.Call || instruction.Op == OpCodes.Callvirt)
                    && Intrinsic(instruction) is { Result.Kind: TypeKind.Array } sequenceIntrinsic
                )
                    RememberArrayTypes(sequenceIntrinsic.Result);
                // Every instruction that names a method to compile: calls, object creation and method
                // pointers, except the Object constructor and intrinsics. Resolve the token to a definition
                // in the caller's generic context (which discovers the target), apply a constrained. prefix,
                // and record the result for this call site; Target reads it back later.
                if (
                    instruction.Op is var opcode
                    && (
                        opcode == OpCodes.Call
                        || opcode == OpCodes.Callvirt
                        || opcode == OpCodes.Newobj
                        || opcode == OpCodes.Ldftn
                        || opcode == OpCodes.Ldvirtftn
                    )
                    && !IsObjectConstructor(instruction)
                    && Intrinsic(instruction) == null
                )
                {
                    var resolved = ResolveConstrained(instruction, method, ResolveMethod(instruction, method));
                    // A call whose argument was pushed by ldc.i4.m1 directly before it: if it is
                    // Thread.Sleep(-1), that is Sleep(Timeout.Infinite), and ParkInfiniteSleep is set, ParkTarget
                    // redirects the call to the Park method of the same class. Any other call passes unchanged.
                    if (opcode == OpCodes.Call && precedingInstruction?.Op == OpCodes.Ldc_I4_M1)
                        resolved = ParkTarget(resolved);
                    callTargets.Add((identity, instruction.Offset), resolved);
                    // A method whose address is taken needs an entry point a delegate can call.
                    if (opcode == OpCodes.Ldftn || opcode == OpCodes.Ldvirtftn)
                        RememberDelegatePointer(
                            callTargets[(identity, instruction.Offset)],
                            opcode == OpCodes.Ldvirtftn
                        );
                }
                // Instance field access: resolve the field now, which lays out its owner.
                if (
                    instruction.Op == OpCodes.Ldfld
                    || instruction.Op == OpCodes.Stfld
                    || instruction.Op == OpCodes.Ldflda
                )
                    Field(instruction);
                // constrained. must stand directly before a callvirt. When that call is an intrinsic, only
                // the intrinsics written for a constrained receiver are accepted: the ones listed and those
                // whose tag starts with "constrained_".
                if (instruction.Op == OpCodes.Constrained)
                {
                    var next = instructions.FirstOrDefault(candidate => candidate.Offset == instruction.Next);
                    if (next == null || next.Op != OpCodes.Callvirt)
                        throw new CompilationException("constrained must immediately precede callvirt");
                    if (
                        Intrinsic(next) is { } constrainedIntrinsic
                        && constrainedIntrinsic.Special
                            is not (
                                "bool_string"
                                or "enum_string"
                                or "nullable_instance"
                                or "float_string"
                                or "type_metadata_known"
                            )
                        && !constrainedIntrinsic.Special.StartsWith("constrained_")
                    )
                        throw new CompilationException("Unsupported constrained intrinsic");
                }
                // newarr: register the array type (its descriptor symbol) and lay out a struct element type.
                if (instruction.Op == OpCodes.Newarr)
                    NewArrayType(instruction);
                // box, unbox, unbox.any: register the value type as one that exists in boxed form.
                if (
                    instruction.Op == OpCodes.Box
                    || instruction.Op == OpCodes.Unbox
                    || instruction.Op == OpCodes.Unbox_Any
                )
                    RememberBox(TokenType(instruction));
                // isinst, castclass: the type test needs the target type to exist in the program. A value
                // type target is tested against its boxed form; a class, interface or struct of the assembly
                // gets a layout (delegates have none); an array type gets a descriptor symbol.
                if (instruction.Op == OpCodes.Isinst || instruction.Op == OpCodes.Castclass)
                {
                    var castType = TokenType(instruction);
                    if (Boxable(castType))
                        RememberBox(castType);
                    if (!castType.Definition.IsNil && castType.Kind != TypeKind.Delegate)
                        Layout(castType);
                    if (castType.Kind == TypeKind.Array && !arrays.ContainsKey(castType))
                        arrays.Add(castType, "ha_array_" + arrays.Count);
                }
                // ldtoken: validate the token; for a field with initial data this also captures the bytes.
                if (instruction.Op == OpCodes.Ldtoken)
                    DataToken(instruction);
                // String literals are collected so that each distinct text is emitted once. string.Empty is
                // loaded with ldsfld and is served by the literal "".
                if (instruction.Op == OpCodes.Ldstr)
                {
                    if (!objects)
                        throw new CompilationException("Strings require the object profile");
                    RememberLiteral(Literal(instruction));
                }
                if (instruction.Op == OpCodes.Ldsfld && IsStringEmpty(instruction))
                    RememberLiteral("");
                // Any other static field access, except IntPtr.Zero and UIntPtr.Zero, which are constants:
                // resolve the field, which sets up the static storage of its class.
                else if (
                    (
                        instruction.Op == OpCodes.Ldsfld
                        || instruction.Op == OpCodes.Stsfld
                        || instruction.Op == OpCodes.Ldsflda
                    )
                    && NativeIntegerConstant(instruction) == null
                )
                    StaticField(instruction);
            }
        }
        // Prefix the message with the name of this method once. Discover is recursive, so the exception passes
        // through the handlers of all enclosing discoveries; the flag keeps them from adding their names too.
        catch (CompilationException ex)
        {
            if (ex.HasDiscoveryContext)
                throw;
            throw new CompilationException($"{name}: {ex.Message}") { HasDiscoveryContext = true };
        }
        finally
        {
            activeMethod = previousMethod;
        }
        return method;
    }

    // The helpers below classify instructions by opcode name (the lower-case dotted names of
    // System.Reflection.Emit, passed as `n`). The verifier and the emitter share them.
    /// <summary>
    /// The argument or local index of a variable instruction, whichever form it has. The one-byte forms carry
    /// the index as the last character of the name ("ldloc.2"); the others (".s" and the long form) carry it
    /// in the operand.
    /// </summary>
    /// <param name="instruction">An ldarg, ldarga, starg, ldloc, ldloca or stloc instruction.</param>
    /// <param name="prefix">
    /// The family name without a suffix, such as "ldloc". It is needed to recognize the one-byte form by the
    /// length of the name: prefix, a dot and one digit.
    /// </param>
    internal static int VariableIndex(Instruction instruction, string prefix) =>
        instruction.Op.Name!.Length == prefix.Length + 2 && char.IsDigit(instruction.Op.Name[^1])
            ? instruction.Op.Name[^1] - '0'
            : instruction.Operand;

    /// <summary>True for ldarg in any form (ldarg, ldarg.s, ldarg.0 to ldarg.3), but not for ldarga.</summary>
    internal static bool LoadArg(string opcodeName) => opcodeName.StartsWith("ldarg.") || opcodeName == "ldarg";

    /// <summary>True for ldloc in any form, but not for ldloca.</summary>
    internal static bool LoadLocal(string opcodeName) => opcodeName.StartsWith("ldloc.") || opcodeName == "ldloc";

    /// <summary>True for stloc in any form.</summary>
    internal static bool StoreLocal(string opcodeName) => opcodeName.StartsWith("stloc.") || opcodeName == "stloc";

    /// <summary>True for starg in any form.</summary>
    internal static bool StoreArg(string opcodeName) => opcodeName.StartsWith("starg.") || opcodeName == "starg";

    /// <summary>
    /// True for the two-operand arithmetic, bitwise, shift and comparison instructions that are available in
    /// both profiles. Division, remainder and the overflow-checked forms are not in this list; see
    /// <c>NumericInstruction</c> for the full set of the object profile.
    /// </summary>
    internal static bool Binary(string opcodeName) =>
        opcodeName
            is "add"
                or "sub"
                or "mul"
                or "and"
                or "or"
                or "xor"
                or "shl"
                or "shr"
                or "shr.un"
                or "ceq"
                or "cgt"
                or "cgt.un"
                or "clt"
                or "clt.un";

    /// <summary>
    /// True when <see cref="Compile"/> created the binding resolver itself, so that <see cref="Dispose"/> must
    /// dispose it. A resolver passed to the constructor belongs to the caller.
    /// </summary>
    private bool ownsBindingResolver;

    /// <summary>
    /// Closes the assembly and PDB files and disposes the resolver this instance created. The files are
    /// closed also when disposing the resolver throws.
    /// </summary>
    public void Dispose()
    {
        try
        {
            if (ownsBindingResolver)
                bindingResolver?.Dispose();
        }
        finally
        {
            pdbProvider?.Dispose();
            pe.Dispose();
            stream.Dispose();
        }
    }
}
