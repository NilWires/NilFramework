using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

// LLVM IR text emission: the module preamble and the body of every managed method.
//
// This part of AotCompiler runs after method discovery, layout and IL verification. It writes two things into
// the .ll text that clang compiles afterwards:
//   - EmitRuntimeDeclarations: the declarations of the C runtime (ha_* functions and structures), the LLVM struct
//     type of every managed type, and the type descriptor (%ha_type_info) the collector and casts read.
//   - EmitMethod: one LLVM function per verified method. The IL evaluation stack is not kept in SSA values; every
//     stack position, argument and local has a memory slot, every IL instruction becomes one basic block named
//     il<offset>, and each block loads its operands from the slots and stores its results back. LLVM's own passes
//     turn the slots into registers.
//
// Conventions of the emitted code that the rest of this file relies on:
//   - %ctx is the runtime context (HaContext) and is the first parameter of every function when the managed
//     object profile is on (the field `objects`).
//   - A managed exception is not unwound by the native stack. The runtime keeps one pending exception in the
//     context; after every call that can throw, the emitted code asks ha_exception_pending and branches to a
//     route block. ExceptionLowering (ExceptionLowering.cs) builds these routes, the finally continuations and
//     the failure blocks that raise a runtime exception of a given kind.
//   - References the collector must see live in the %roots array of the function, registered with ha_roots_push
//     and released with ha_roots_pop. A managed pointer (byref) is the pair { address, owner }: the address that
//     is read or written and the object that keeps this address alive (null when it points into the frame).
//   - Debug metadata (!DI...) nodes are collected in the `debug` list through AddDebug; a node is referred to by
//     its index in that list.
//
// Numeric opcodes, intrinsic families, boxing, sequences, static storage and exception routing are emitted by the
// other partial files; this file calls them.
public sealed partial class AotCompiler
{
    /// <summary>
    /// Writes the module-level part of the LLVM IR that every method body refers to: runtime function declarations,
    /// runtime structure types, the struct type and the type descriptor of each laid-out managed type, the
    /// descriptors of delegate types, and the globals of boxes and sequences.
    /// </summary>
    /// <param name="output">The LLVM IR text of the module being built.</param>
    private void EmitRuntimeDeclarations(StringBuilder output)
    {
        // Optional runtime parts (object cloning, weak references, stack traces): declared only when the
        // corresponding feature flag of this compilation is set.
        if (memberwiseClone)
            output.AppendLine("declare ptr @hex_object_clone(ptr,ptr)");
        if (weakReferencesEnabled)
            output.AppendLine("declare void @hex_weak_bind(ptr,ptr,ptr)\ndeclare ptr @hex_weak_read(ptr,ptr)");
        // %hex_trace_frame is the per-call record EmitMethod fills in: method name (UTF-16 pointer, length), current
        // IL offset, file name (pointer, length), current source line.
        if (stackTraceEnabled)
            output.AppendLine(
                "%hex_trace_frame = type { ptr, i32, i32, ptr, i32, i32 }\n@hex_trace_frame_type = external constant %ha_type_info\ndeclare ptr @hex_stack_trace(ptr,ptr)"
            );
        // Collector entry points, delegate traversal and native callback registration.
        output.AppendLine("declare i32 @ha_collect(ptr)\ndeclare i32 @ha_heap_stats(ptr,ptr)");
        output.AppendLine("declare void @ha_delegate_visit(ptr,ptr,ptr,ptr,ptr,ptr)");
        output.AppendLine(
            "declare i32 @ha_callback_unregister(ptr,i32)\ndeclare i32 @ha_callback_is_registered(ptr,i32)\ndeclare ptr @ha_callback_take_exception(ptr,i32)"
        );
        // Exception handling structures, mirroring the runtime header:
        //   %ha_eh_frame    { previous frame, owning root frame, search function, environment, current IL offset }
        //   %ha_eh_state    { exception, target frame, handler, searched } saved while a finally block runs
        //   %ha_eh_boundary { previous frame }
        // and the functions that register a frame, search for a handler, run a filter and suspend/resume a search.
        output.AppendLine(
            "%ha_eh_frame = type { ptr, ptr, ptr, ptr, i32 }\n%ha_eh_state = type { ptr, ptr, i32, i32 }\n%ha_eh_boundary = type { ptr }\ndeclare i32 @ha_eh_push(ptr, ptr, ptr, ptr, ptr)\ndeclare void @ha_eh_search(ptr)\ndeclare i32 @ha_eh_selected(ptr, ptr)\ndeclare i32 @ha_filter_invoke(ptr, ptr, ptr)\ndeclare ptr @ha_eh_suspend(ptr, ptr)\ndeclare void @ha_eh_resume(ptr, ptr)\ndeclare void @ha_eh_boundary_enter(ptr, ptr)\ndeclare void @ha_eh_boundary_leave(ptr, ptr)"
        );
        // %ha_value_root { next, owning root frame, data, type }: registers a struct that lives in the frame and
        // contains references, so that the collector scans it in place.
        output.AppendLine(
            "%ha_value_root = type { ptr, ptr, ptr, ptr }\ndeclare i32 @ha_value_root_push(ptr, ptr, ptr, ptr, ptr)"
        );
        // %ha_root_frame { previous frame, slot array, slot count, owning context }: one per function call.
        output.AppendLine($"%ha_root_frame = type {{ ptr, ptr, {SizeType}, ptr }}");
        // Delegates: runtime descriptors of the built-in delegate types and the create/invoke/combine functions.
        output.AppendLine(
            "@ha_delegate_base_type = external constant %ha_type_info\n@ha_action_type = external constant %ha_type_info\n@ha_pin_callback_type = external constant %ha_type_info\ndeclare ptr @ha_delegate_new(ptr, ptr, ptr, ptr, i32, i32)\ndeclare void @ha_delegate_invoke0(ptr, ptr)\ndeclare void @ha_delegate_invoke1(ptr, ptr, ptr)\ndeclare void @ha_delegate_invoke2(ptr, ptr, ptr, ptr)\ndeclare ptr @ha_delegate_combine(ptr, ptr, ptr)\ndeclare ptr @ha_delegate_remove(ptr, ptr, ptr)\ndeclare i32 @ha_delegate_equal(ptr, ptr, ptr)"
        );
        // %ha_exception { object header, message, inner exception, parameter name, default-message word,
        // type message characters, type message length }: the base part of every exception object.
        output.AppendLine("%ha_exception = type { ptr, ptr, ptr, ptr, i32, ptr, i32 }");
        // %ha_type_info is the type descriptor (HaType in the runtime header):
        // { ABI version, object size in bytes, number of reference fields, pointer to their byte offsets,
        //   kind (0 = fixed-size object, 4 = value type, ...), element size, base type descriptor }.
        output.AppendLine("%ha_type_info = type { i32, i32, i32, ptr, i32, i32, ptr }");
        // The descriptor of System.Object itself: ABI 5, one pointer of header, no reference fields, no base.
        output.AppendLine(
            $"@ha_base_object_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 {pointerBits / 8}, i32 0, ptr null, i32 0, i32 0, ptr null }}"
        );
        // ABI markers exported by the runtime. Their names carry the ABI number and the pointer width; the entry
        // method loads two of them and compares the values before running (see the ha_entry check in EmitMethod).
        output.AppendLine("@ha_numeric_abi_1 = external constant i32\n@ha_runtime_abi_5 = external constant i32");
        output.AppendLine($"@ha_runtime_abi_5_ptr{pointerBits} = external constant i32");
        // Root frame registration, object allocation and the trap used for unrecoverable states.
        output.AppendLine(
            $"declare i32 @ha_roots_push(ptr, ptr, ptr, {SizeType})\ndeclare i32 @ha_roots_pop(ptr, ptr)\ndeclare ptr @ha_alloc(ptr, ptr)\ndeclare void @llvm.trap()"
        );
        if (optimizeManaged)
            output.AppendLine("declare void @llvm.assume(i1)");
        // Runtime descriptors of strings and of the built-in exception types, and the type tests.
        output.AppendLine("@ha_string_type = external constant %ha_type_info");
        output.AppendLine(
            "@ha_exception_types = external constant [19 x %ha_type_info]\ndeclare i32 @ha_object_is(ptr, ptr)\ndeclare i32 @ha_exception_matches_type(ptr, ptr)"
        );
        // ABI-5 pending() reads only its HaContext; it cannot collect, mutate or
        // call managed code. Unknown native calls still invalidate this read.
        // The type of an object is the first word of its header. Optimized code compares it in place; the copy in
        // the runtime stays the definition that is linked.
        output.AppendLine(
            optimizeManaged
                ? $"define available_externally i32 @ha_object_type_equals(ptr %object, ptr %type) alwaysinline nounwind {{\nentry:\n  %missing = icmp eq ptr %object, null\n  br i1 %missing, label %no, label %compare\ncompare:\n  %actual = load ptr, ptr %object, align {pointerBits / 8}\n  %same = icmp eq ptr %actual, %type\n  %result = zext i1 %same to i32\n  ret i32 %result\nno:\n  ret i32 0\n}}"
                : "declare i32 @ha_object_type_equals(ptr, ptr)"
        );
        output.AppendLine(
            "declare ptr @ha_exception_pending(ptr)"
                + (optimizeManaged ? " nounwind willreturn memory(argmem: read)" : "")
        );
        // Raising, taking, restoring and constructing exceptions.
        output.AppendLine(
            "declare ptr @ha_exception_take(ptr)\ndeclare void @ha_exception_restore(ptr, ptr)\ndeclare void @ha_exception_raise(ptr, i32)\ndeclare void @ha_exception_raise_status(ptr, i32)\ndeclare void @ha_exception_throw(ptr, ptr)\ndeclare void @ha_debug_exception(ptr, ptr, i32)\ndeclare i32 @ha_exception_matches(ptr, i32)"
        );
        output.AppendLine(
            "declare ptr @ha_exception_new(ptr, i32, ptr, ptr)\ndeclare ptr @ha_exception_message(ptr, ptr)\ndeclare ptr @ha_exception_inner(ptr, ptr)"
        );
        output.AppendLine(
            "declare void @ha_exception_set_type_message(ptr, ptr, i32)\ndeclare void @ha_exception_init(ptr, ptr, i32, ptr, ptr, ptr, i32)\ndeclare ptr @ha_exception_create(ptr, i32, ptr, ptr, ptr, i32)\ndeclare ptr @ha_exception_param(ptr, ptr)"
        );
        // LLVM overflow-reporting arithmetic for 32- and 64-bit operands, signed and unsigned; each returns the
        // result and an overflow bit.
        foreach (string operation in new[] { "sadd", "uadd", "ssub", "usub", "smul", "umul" })
        foreach (int width in new[] { 32, 64 })
            output.AppendLine(
                $"declare {{ i{width}, i1 }} @llvm.{operation}.with.overflow.i{width}(i{width}, i{width})"
            );
        EmitNumericDeclarations(output);
        // The LLVM struct type of every laid-out managed type, base types before derived ones.
        foreach (var layout in layouts.Values.OrderBy(typeLayout => InheritanceDepth(typeLayout.Type)))
        {
            string type = "%" + layout.Symbol;
            // A value type consists of its fields only. A class starts with its base part: the struct of the base
            // class when the base has a type definition, %ha_exception when the base is a built-in exception
            // type, otherwise the one-pointer object header. The fields of the class follow.
            var fields = (
                layout.ValueType
                    ? Array.Empty<string>()
                    : new[]
                    {
                        layout.Base is { Definition.IsNil: false } baseType ? "%" + Layout(baseType).Symbol
                        : layout.Base?.Kind == TypeKind.Exception ? "%ha_exception"
                        : "ptr",
                    }
            )
                .Concat(layout.Fields.Select(field => field.Type.Llvm))
                .ToList();
            // A value type without fields gets a single i8 member instead of an empty struct.
            if (fields.Count == 0)
                fields.Add("i8");
            output.AppendLine($"{type} = type {{ {string.Join(", ", fields)} }}");
        }
        // The type descriptor of every laid-out managed type: @<symbol>_info, and @<symbol>_refs when the type
        // has reference fields.
        foreach (var layout in layouts.Values.OrderBy(typeLayout => InheritanceDepth(typeLayout.Type)))
        {
            string type = "%" + layout.Symbol;
            // The byte offset of every reference inside the type. ReferencePaths gives each as a path of field
            // indices (through nested structs and base parts); a getelementptr from a null pointer converted to
            // an integer makes LLVM compute the offset for the target data layout.
            var offsetsList = ReferencePaths(layout)
                .Select(path =>
                    $"i32 ptrtoint (ptr getelementptr ({type}, ptr null, i32 0, {string.Join(", ", path.Select(fieldIndex => "i32 " + fieldIndex))}) to i32)"
                )
                .ToList();
            string offsets = "null";
            if (offsetsList.Count > 0)
            {
                offsets = "@" + layout.Symbol + "_refs";
                output.AppendLine(
                    $"{offsets} = private constant [{offsetsList.Count} x i32] [{string.Join(", ", offsetsList)}]"
                );
            }
            // The size is computed the same way (address of element 1 from a null pointer). Kind is 4 for a value
            // type and 0 for a fixed-size object.
            output.AppendLine(
                $"@{layout.Symbol}_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 ptrtoint (ptr getelementptr ({type}, ptr null, i32 1) to i32), i32 {offsetsList.Count}, ptr {offsets}, i32 {(layout.ValueType ? 4 : 0)}, i32 0, ptr {(layout.Base == null ? "null" : TypeInfo(layout.Base))} }}"
            );
        }
        // A descriptor for every delegate type the program uses. The layout numbers do not depend on the delegate
        // type: two references at one and two pointer sizes from the start of the object, and an object size of
        // four pointers plus eight bytes. The base type is the runtime's delegate base.
        foreach (var type in signatures.DelegateInstances.ToArray())
        {
            string name = DelegateDescriptor(type);
            int pointerBytes = pointerBits / 8;
            output.AppendLine(
                $"@{name}_refs = private constant [2 x i32] [i32 {pointerBytes}, i32 {pointerBytes * 2}]"
            );
            output.AppendLine(
                $"@{name} = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 {pointerBytes * 4 + 8}, i32 2, ptr @{name}_refs, i32 0, i32 0, ptr @ha_delegate_base_type }}"
            );
        }
        EmitBoxingGlobals(output);
        EmitSequenceGlobals(output);
    }

    /// <summary>
    /// Writes the LLVM function of one managed method: the prologue (slots, root frame, exception frame, debug
    /// declarations), one basic block per IL instruction, and the exception routes.
    /// </summary>
    /// <param name="output">The LLVM IR text of the module being built.</param>
    /// <param name="methodModel">The method to emit.</param>
    /// <param name="body">
    /// The result of IL verification: for every reachable instruction offset, the types on the evaluation stack
    /// when the instruction starts. Instructions without an entry are unreachable and are not emitted.
    /// </param>
    /// <param name="outlinedFilter">
    /// Null to emit the method itself. Otherwise the exception filter of this method to emit as a separate
    /// function: it contains only the instructions of the filter block, returns the Int32 that endfilter produces,
    /// and reaches the arguments and locals of the method through an environment pointer instead of owning them.
    /// </param>
    private void EmitMethod(
        StringBuilder output,
        MethodModel methodModel,
        VerifiedBody body,
        Handler? outlinedFilter = null
    )
    {
        var original = methodModel;
        // An outlined filter is emitted as a copy of the method reduced to the filter block: its own symbol, no
        // exception regions, an Int32 result, and only the instructions and verified stack states of the filter.
        if (outlinedFilter != null)
        {
            methodModel = methodModel with
            {
                Symbol = FilterSymbol(original, outlinedFilter),
                Name = methodModel.Name + " [filter]",
                Regions = [],
                Signature = new System.Reflection.Metadata.MethodSignature<CliType>(
                    methodModel.Signature.Header,
                    CliType.Int32,
                    methodModel.Signature.RequiredParameterCount,
                    methodModel.Signature.GenericParameterCount,
                    methodModel.Signature.ParameterTypes
                ),
                Instructions = methodModel
                    .Instructions.Where(instruction => outlinedFilter.InFilter(instruction.Offset))
                    .ToList(),
            };
            body = new(
                body.Inputs.Where(input => outlinedFilter.InFilter(input.Key))
                    .ToDictionary(input => input.Key, input => input.Value)
            );
        }
        // The IL offset where execution of this function starts: 0, or the first instruction of the filter.
        int firstOffset = outlinedFilter?.Region.FilterOffset ?? 0;
        // ---- Debug information of the function ----
        // Sequence points map IL offsets to source lines; hidden ones carry no line. Without a PDB the list is
        // empty, the assembly path stands in for the source file and every line is 1.
        var points = pdb?.GetMethodDebugInformation(methodModel.Handle)
            .GetSequencePoints()
            .Where(sequencePoint => !sequencePoint.IsHidden)
            .ToArray()
            ?? [];
        string source = assemblyPath;
        var document = points.Length > 0 ? points[0].Document : default;
        if (pdb != null && !document.IsNil)
            source = pdb.GetString(pdb.GetDocument(document).Name);
        // The index of the !DIFile node of the source file, and the line given to the function itself.
        int file = FileDebug(source),
            firstLine = points.Length > 0 ? points[0].StartLine : 1;
        // Debug type nodes already created for this method, by type, so that each is described once.
        var numericDebug = new Dictionary<CliType, int>();
        // Returns the reference ("!<index>" or "null") to the debug type node that describes values of a type.
        string DebugType(CliType type)
        {
            if (type == CliType.Void)
                return "null";
            if (type.IsReference)
                return "!" + referenceType;
            if (type.IsByRef)
            {
                // A debug slot contains the address component; its GC owner is
                // stored separately. Describing it as Int32 loses the address
                // when LLVM promotes the slot to a register.
                if (!numericDebug.TryGetValue(type, out int id))
                {
                    id = AddDebug(
                        $"!DIDerivedType(tag: DW_TAG_pointer_type, baseType: {DebugType(type.Element!)}, size: {pointerBits})"
                    );
                    numericDebug.Add(type, id);
                }
                return "!" + id;
            }
            // Integers and floats: a DWARF base type with the size and signedness of the CLI type.
            if (type.IsInteger || type.IsFloat)
            {
                if (!numericDebug.TryGetValue(type, out int id))
                {
                    string encoding =
                        type.IsFloat ? "DW_ATE_float"
                        : type.Kind
                            is TypeKind.NativeUInt
                                or TypeKind.UInt64
                                or TypeKind.UInt32
                                or TypeKind.UInt16
                                or TypeKind.Byte
                                or TypeKind.Char
                            ? "DW_ATE_unsigned"
                        : "DW_ATE_signed";
                    id = AddDebug($"!DIBasicType(name: \"{type.Kind}\", size: {type.Bits}, encoding: {encoding})");
                    numericDebug.Add(type, id);
                }
                return "!" + id;
            }
            // Everything else (structs, method handles) is described as the module-wide integer debug type.
            return "!" + intType;
        }
        // The subprogram node: its type lists the return type and then the argument types.
        int types = AddDebug(
            $"!{{{string.Join(", ", new[] { DebugType(methodModel.Signature.ReturnType) }.Concat(methodModel.Arguments.Select(DebugType)))}}}"
        );
        int subType = AddDebug($"!DISubroutineType(types: !{types})");
        int subprogram = AddDebug(
            $"distinct !DISubprogram(name: \"{Escape(methodModel.Name)}\", linkageName: \"{methodModel.Symbol}\", scope: !{file}, file: !{file}, line: {firstLine}, type: !{subType}, scopeLine: {firstLine}, spFlags: DISPFlagDefinition, unit: !{unit})"
        );
        // The location given to prologue instructions that need one.
        int startLoc = AddDebug($"!DILocation(line: {firstLine}, column: 1, scope: !{subprogram})");
        // The local scopes of the PDB as lexical blocks: IL range [Start, End) and the index of the debug node.
        var lexicalScopes = new List<(int Start, int End, int Id)>();
        // For each local variable index, the debug node of the scope that declares it.
        var localDebugScopes = new Dictionary<int, int>();
        // Scopes are visited outermost first (by start, then longest first), so the parent of a scope, the
        // smallest already created scope that contains it, exists when the scope is created.
        if (pdb != null)
            foreach (
                var scope in pdb.GetLocalScopes(methodModel.Handle)
                    .Select(pdb.GetLocalScope)
                    .OrderBy(localScope => localScope.StartOffset)
                    .ThenByDescending(localScope => localScope.Length)
            )
            {
                int end = scope.StartOffset + scope.Length;
                int parent = lexicalScopes
                    .Where(lexicalScope => lexicalScope.Start <= scope.StartOffset && lexicalScope.End >= end)
                    .OrderBy(lexicalScope => lexicalScope.End - lexicalScope.Start)
                    .Select(lexicalScope => lexicalScope.Id)
                    .DefaultIfEmpty(subprogram)
                    .First();
                // The line of the block: the last sequence point at or before the start of the scope.
                var point = points.LastOrDefault(sequencePoint => sequencePoint.Offset <= scope.StartOffset);
                int line = point.StartLine > 0 ? point.StartLine : firstLine;
                int id = AddDebug(
                    $"distinct !DILexicalBlock(scope: !{parent}, file: !{file}, line: {line}, column: 1)"
                );
                lexicalScopes.Add((scope.StartOffset, end, id));
                foreach (var localHandle in scope.GetLocalVariables())
                    localDebugScopes[pdb.GetLocalVariable(localHandle).Index] = id;
            }
        // ---- Function signature ----
        // The IL arguments (including `this`) become the parameters %a0, %a1, ...
        var arguments = methodModel.Arguments.Select((type, i) => $"{type.Llvm} %a{i}").ToList();
        // The entry point of a program with top-level statements is Main(string[] args). The startup code calls the
        // entry with the context only: there is no command line, and args is null.
        bool entryArguments = EntryTakesArguments(methodModel);
        if (entryArguments)
            arguments.Clear();
        // With the managed object profile the runtime context is always the first parameter.
        if (objects)
            arguments.Insert(0, "ptr %ctx");
        // A filter function has the fixed signature the runtime calls (HaFilter): the context, the environment
        // of the enclosing method call, and the exception being tested.
        if (outlinedFilter != null)
            arguments = ["ptr %ctx", "ptr %environment", "ptr %filter_exception"];
        // With stack traces on, the method name and the file name are emitted as UTF-16 constants that the
        // trace frame of each call points to. The file name is empty when there are no sequence points.
        string traceName = methodModel.Name,
            traceFile = points.Length > 0 ? Path.GetFileName(source) : "";
        if (stackTraceEnabled)
        {
            output.AppendLine(
                $"@{methodModel.Symbol}_trace_name = private constant [{traceName.Length} x i16] [{string.Join(", ", traceName.Select(character => "i16 " + (int)character))}]"
            );
            output.AppendLine(
                traceFile.Length == 0
                    ? $"@{methodModel.Symbol}_trace_file = private constant [1 x i16] zeroinitializer"
                    : $"@{methodModel.Symbol}_trace_file = private constant [{traceFile.Length} x i16] [{string.Join(", ", traceFile.Select(character => "i16 " + (int)character))}]"
            );
        }
        // A borrowed method (see AnalyzeBorrowedRoots in ManagedOptimization.cs) only forwards references that
        // its caller already keeps rooted, so it registers no root frame of its own and gets internal linkage.
        bool borrowed =
            objects && !stackTraceEnabled && outlinedFilter == null && borrowedRoots.Contains(methodModel.Identity);
        // These functions have only verified managed call sites, which enter
        // with no pending exception. Native entry/callback boundaries keep checks.
        output.AppendLine(
            $"define {(borrowed ? "internal " : "")}{methodModel.Signature.ReturnType.Llvm} @{methodModel.Symbol}({string.Join(", ", arguments)}) {InlinePolicy(methodModel)} !dbg !{subprogram} {{\nentry:"
        );
        // ---- Prologue: everything below up to the instruction loop is emitted into the entry block ----
        // The entry method has no %a0 parameter; define it as a null pointer so the body can use it as args.
        if (entryArguments)
            output.AppendLine("  %a0 = getelementptr i8, ptr null, i32 0");
        // The size and alignment of a pointer in bytes.
        int pointerAlign = pointerBits / 8;
        // A buffer for the heap statistics intrinsic, for methods that use it.
        if (objects && NeedsGcStats(methodModel))
            output.AppendLine($"  %gc_heap_stats = alloca [9 x {SizeType}], align {pointerAlign}");
        // Whether this function registers its %roots array with the collector. Borrowed and frameless methods
        // (methods the optimizer proved need no protection) skip it, unless stack traces need the frame; an
        // outlined filter always registers.
        bool registerRoots =
            objects
            && (
                stackTraceEnabled
                || outlinedFilter != null
                || !(borrowedRoots.Contains(methodModel.Identity) || frameless.Contains(methodModel.Identity))
            );
        // The layout of the %roots array, by index:
        //   [0, arguments)                  one slot per argument
        //   [.., + locals)                  one slot per local
        //   [baseStack, + MaxStack)         one slot per evaluation stack position (%p0, %p1, ...)
        //   baseStack + MaxStack            %newroot: an object just allocated, before it is on the stack
        //   [.., + regions)                 one slot per exception handler (%ehslot<id>, see ExceptionLowering)
        //   [originalRoots, + MaxStack + 1) %callroot<j>: call arguments kept alive while the callee runs
        // A slot of a non-reference argument, local or stack position stays null or holds the owner of a byref.
        int originalRoots =
            methodModel.Arguments.Length
            + methodModel.Locals.Length
            + methodModel.MaxStack
            + 1
            + methodModel.Regions.Length;
        int roots = originalRoots + (objects ? methodModel.MaxStack + 1 : 0);
        int baseStack = methodModel.Arguments.Length + methodModel.Locals.Length;
        // The handler structure of the method. A filter function has no regions of its own, so it gets an empty
        // model. `flow` produces the labels of exception routes; it exists only with the managed object profile.
        var exceptionModel =
            outlinedFilter == null ? exceptionModels[methodModel.Identity] : new ExceptionModel(this, methodModel);
        var flow = objects
            ? new ExceptionLowering(
                methodModel,
                exceptionModel,
                output,
                roots,
                SizeType,
                registerRoots,
                registerRoots ? methodModel.MaxStack + 1 : 0
            )
            : null;
        if (objects)
        {
            // The trace frame of this call, with pointers to the fields updated before every instruction
            // (%trace_ip: IL offset, %trace_line: source line), and the value root that links it to the runtime.
            if (stackTraceEnabled)
            {
                output.AppendLine(
                    $"  %trace_frame = alloca %hex_trace_frame, align {pointerAlign}\n  store %hex_trace_frame {{ ptr @{methodModel.Symbol}_trace_name, i32 {traceName.Length}, i32 0, ptr @{methodModel.Symbol}_trace_file, i32 {traceFile.Length}, i32 0 }}, ptr %trace_frame\n  %trace_ip = getelementptr %hex_trace_frame, ptr %trace_frame, i32 0, i32 2\n  %trace_line = getelementptr %hex_trace_frame, ptr %trace_frame, i32 0, i32 5\n  %trace_root = alloca %ha_value_root, align {pointerAlign}\n  store %ha_value_root zeroinitializer, ptr %trace_root"
                );
            }
            // The root frame header and the zeroed root array; a null slot holds no object.
            output.AppendLine(
                $"  %rootframe = alloca %ha_root_frame, align {pointerAlign}\n  store %ha_root_frame zeroinitializer, ptr %rootframe, align {pointerAlign}"
            );
            output.AppendLine(
                $"  %roots = alloca [{roots} x ptr], align {pointerAlign}\n  store [{roots} x ptr] zeroinitializer, ptr %roots, align {pointerAlign}"
            );
            output.AppendLine(
                $"  %newroot = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {baseStack + methodModel.MaxStack}"
            );
            // Handler slots (%ehslot<id>) and the continuation state of finally blocks.
            flow!.Prologue();
            for (int j = 0; j <= methodModel.MaxStack; j++)
                output.AppendLine(
                    $"  %callroot{j} = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {originalRoots + j}"
                );
        }
        // Search frames are for catch/filter selection. A finally-only method
        // unwinds through explicit continuations and cannot select a handler.
        // Keep its GC frame and finally state, without spilling locals/IP to an
        // environment that no search callback can use.
        bool hasHandlers =
            outlinedFilter == null
            && methodModel.Regions.Length != 0
            && (!optimizeManaged || methodModel.Regions.Any(region => region.Kind != ExceptionRegionKind.Finally));
        // The environment is an array of 2 * captureCount pointers: for each argument and local, the address of
        // its slot, and in the second half the address of its byref owner slot (null when it is not a byref).
        // It is handed to the runtime with the search function, and an outlined filter of this method receives
        // it as %environment and reaches the variables through it (see Allocate).
        // %eh_ip points to the field of the frame that holds the IL offset being executed.
        int captureCount = methodModel.Arguments.Length + methodModel.Locals.Length;
        if (hasHandlers)
            output.AppendLine(
                $"  %ehframe = alloca %ha_eh_frame, align {pointerAlign}\n  store %ha_eh_frame zeroinitializer, ptr %ehframe\n  %eh_ip = getelementptr %ha_eh_frame, ptr %ehframe, i32 0, i32 4\n  %environment = alloca [{Math.Max(1, captureCount * 2)} x ptr], align {pointerAlign}"
            );
        // Frame slots that hold a struct with references in it. Each is registered with ha_value_root_push so
        // the collector scans the struct where it is.
        var aggregateRoots = new List<(string Slot, CliType Type)>();
        // Defines the storage %<slot> of an argument or local of the given type. rootIndex is the index of the
        // variable in %roots (and in the environment).
        void Allocate(string slot, CliType type, int rootIndex)
        {
            if (type.Kind == TypeKind.ValueType && ReferencePaths(Layout(type)).Any())
                aggregateRoots.Add((slot, type));
            // A filter function owns no variables: %<slot> is the address of the variable in the frame of the
            // method, read from the environment, and for a byref %<slot>_owner is the address of its owner slot.
            if (outlinedFilter != null)
            {
                output.AppendLine(
                    $"  %{slot}_capture = getelementptr ptr, ptr %environment, {SizeType} {rootIndex}\n  %{slot} = load ptr, ptr %{slot}_capture"
                );
                if (type.IsByRef)
                    output.AppendLine(
                        $"  %{slot}_owner_capture = getelementptr ptr, ptr %environment, {SizeType} {captureCount + rootIndex}\n  %{slot}_owner = load ptr, ptr %{slot}_owner_capture"
                    );
                return;
            }
            // A byref: the { address, owner } pair is on the native stack, and the owner is also kept in the
            // root slot of the variable (%<slot>_owner) where the collector sees it.
            if (type.IsByRef)
            {
                output.AppendLine(
                    $"  %{slot} = alloca {{ ptr, ptr }}, align {pointerAlign}\n  store {{ ptr, ptr }} zeroinitializer, ptr %{slot}\n  %{slot}_owner = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {rootIndex}"
                );
            }
            // An object reference lives directly in its root slot.
            else if (type.IsReference)
                output.AppendLine(
                    $"  %{slot} = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {rootIndex}"
                );
            // A number or a struct: a zeroed stack slot. Structs are aligned to at least 8 bytes.
            else
                output.AppendLine(
                    $"  %{slot} = alloca {type.Llvm}, align {(type.Kind == TypeKind.ValueType ? Math.Max(pointerAlign, 8) : type.Bits / 8)}\n  store {type.Llvm} {type.Zero}, ptr %{slot}, align 4"
                );
        }
        // Make the context visible to a debugger as an artificial variable: copy %ctx to a slot and declare it.
        if (objects)
        {
            int contextVariable = AddDebug(
                $"!DILocalVariable(name: \"{DebugContextName(methodModel)}\", scope: !{subprogram}, file: !{file}, line: {firstLine}, type: !{referenceType}, flags: DIFlagArtificial)"
            );
            output.AppendLine(
                $"  %debug_context = alloca ptr, align {pointerAlign}\n  store ptr %ctx, ptr %debug_context\n  call void @llvm.dbg.declare(metadata ptr %debug_context, metadata !{contextVariable}, metadata !DIExpression()), !dbg !{startLoc}"
            );
        }
        // Arguments: a slot %arg<i> for each, initialized from the parameter %a<i> (a filter function reads the
        // slots of the method instead). The owner of a byref argument is copied to its root slot.
        for (int i = 0; i < methodModel.Arguments.Length; ++i)
        {
            var type = methodModel.Arguments[i];
            Allocate($"arg{i}", type, i);
            if (outlinedFilter == null)
                output.AppendLine(
                    $"  store {type.Llvm} %a{i}, ptr %arg{i}, align {(type.IsReference ? pointerAlign : 4)}"
                );
            if (outlinedFilter == null && type.IsByRef)
                output.AppendLine(
                    $"  %arg_owner{i} = extractvalue {{ ptr, ptr }} %a{i}, 1\n  store ptr %arg_owner{i}, ptr %arg{i}_owner"
                );
            // The source name of the argument for the debugger. Metadata numbers parameters from 1 and does not
            // list `this`, so IL argument i of an instance method is parameter i, of a static method i + 1.
            int sequence = methodModel.IsStatic ? i + 1 : i;
            string name =
                !methodModel.IsStatic && i == 0
                    ? "this"
                    : metadata
                        .GetMethodDefinition(methodModel.Handle)
                        .GetParameters()
                        .Select(parameterHandle => metadata.GetParameter(parameterHandle))
                        .Where(parameter => parameter.SequenceNumber == sequence)
                        .Select(parameter => metadata.GetString(parameter.Name))
                        .FirstOrDefault()
                        ?? $"arg{i}";
            Declare($"arg{i}", name, type, outlinedFilter == null ? i + 1 : 0, i);
        }
        // Locals: a slot %l<i> for each, named from the PDB when it has a name for the index.
        var localNames = new Dictionary<int, string>();
        if (pdb != null)
            foreach (var scope in pdb.GetLocalScopes(methodModel.Handle))
            foreach (var localHandle in pdb.GetLocalScope(scope).GetLocalVariables())
            {
                var local = pdb.GetLocalVariable(localHandle);
                localNames.TryAdd(local.Index, pdb.GetString(local.Name));
            }
        for (int i = 0; i < methodModel.Locals.Length; ++i)
        {
            Allocate($"l{i}", methodModel.Locals[i], methodModel.Arguments.Length + i);
            Declare(
                $"l{i}",
                localNames.GetValueOrDefault(i, $"local{i}"),
                methodModel.Locals[i],
                0,
                methodModel.Arguments.Length + i
            );
        }
        // Fill the environment with the addresses of the argument and local slots and of their owner slots.
        if (hasHandlers)
            for (int i = 0; i < captureCount; i++)
            {
                string slot = i < methodModel.Arguments.Length ? "arg" + i : "l" + (i - methodModel.Arguments.Length);
                var type =
                    i < methodModel.Arguments.Length
                        ? methodModel.Arguments[i]
                        : methodModel.Locals[i - methodModel.Arguments.Length];
                output.AppendLine(
                    $"  %capture{i} = getelementptr ptr, ptr %environment, {SizeType} {i}\n  store ptr %{slot}, ptr %capture{i}\n  %capture_owner{i} = getelementptr ptr, ptr %environment, {SizeType} {captureCount + i}\n  store ptr {(type.IsByRef ? "%" + slot + "_owner" : "null")}, ptr %capture_owner{i}"
                );
            }
        // Evaluation stack slots. Stack position i has one slot per kind of value it can hold; the letter is
        // CliType.StackPrefix:
        //   %s<i> 32-bit integer      %w<i> 64-bit integer      %f<i> float      %d<i> double
        //   %t<i> method pointer      %b<i> byref pair          %p<i> object reference (a root slot; it also
        //                                                             holds the owner of a byref in %b<i>)
        // The 64-bit, floating-point and method pointer slots are created only when the verified stack states
        // of this method contain such a value.
        for (int i = 0; i < methodModel.MaxStack; ++i)
        {
            output.AppendLine($"  %s{i} = alloca i32, align 4");
            if (body.Inputs.Values.Any(stackState => stackState.Any(type => type.Kind == TypeKind.MethodHandle)))
                output.AppendLine($"  %t{i} = alloca ptr, align {pointerAlign}");
            foreach (
                var numeric in body
                    .Inputs.Values.SelectMany(stackState => stackState)
                    .Where(type => type.IsInteger && type.Bits == 64 || type.IsFloat)
                    .GroupBy(type => type.StackPrefix)
                    .Select(samePrefix => samePrefix.First())
            )
                output.AppendLine($"  %{numeric.StackPrefix}{i} = alloca {numeric.Llvm}, align {numeric.Bits / 8}");
            if (objects)
                output.AppendLine($"  %b{i} = alloca {{ ptr, ptr }}, align {pointerAlign}");
            if (objects)
                output.AppendLine(
                    $"  %p{i} = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {baseStack + i}"
                );
        }
        // A struct on the evaluation stack has its own slot per stack position and struct type:
        // %aggregate<i>_<type symbol>. Those with references in them are registered as value roots.
        foreach (
            var valueType in body
                .Inputs.Values.SelectMany(stackState => stackState)
                .Where(type => type.Kind == TypeKind.ValueType)
                .Distinct()
        )
            for (int i = 0; i < methodModel.MaxStack; ++i)
            {
                string slot = $"aggregate{i}_{valueType.Symbol}";
                output.AppendLine(
                    $"  %{slot} = alloca {valueType.Llvm}, align {Math.Max(pointerAlign, 8)}\n  store {valueType.Llvm} zeroinitializer, ptr %{slot}"
                );
                if (ReferencePaths(Layout(valueType)).Any())
                    aggregateRoots.Add((slot, valueType));
            }
        // newobj of a value type calls a constructor whose `this` is a byref to the struct being built. Each
        // such instruction gets its own temporary, %newstruct<IL offset>, for the constructor to fill.
        foreach (
            var instruction in methodModel.Instructions.Where(candidate =>
                candidate.Op == System.Reflection.Emit.OpCodes.Newobj
                && Intrinsic(candidate) == null
                && Target(candidate).Arguments[0].IsByRef
            )
        )
        {
            var valueType = Target(instruction).Arguments[0].Element!;
            string slot = "newstruct" + instruction.Offset;
            output.AppendLine(
                $"  %{slot} = alloca {valueType.Llvm}, align {Math.Max(pointerAlign, 8)}\n  store {valueType.Llvm} zeroinitializer, ptr %{slot}"
            );
            if (ReferencePaths(Layout(valueType)).Any())
                aggregateRoots.Add((slot, valueType));
        }
        // Where the static storage of a class is, once this call of the method has made sure that the class is
        // initialized. The storage does not move and lives as long as the context, and an initialized class stays
        // initialized, so the first access in a call asks the runtime and the later ones read this slot: a loop
        // over a static field does not call the runtime for every element.
        // Key: the symbol of the static storage layout of a class. Value: the name of the slot that caches the
        // storage pointer. One slot is created per class whose static fields this function accesses; accesses
        // that are emitted as constants (native integer constants, String.Empty) are not counted.
        var staticSlots = new Dictionary<string, string>();
        if (objects)
            foreach (
                var access in methodModel.Instructions.Where(candidate =>
                    body.Inputs.ContainsKey(candidate.Offset)
                    && (outlinedFilter != null || exceptionModel.FilterAt(candidate.Offset) == null)
                    && candidate.Op.Name is "ldsfld" or "stsfld" or "ldsflda"
                    && NativeIntegerConstant(candidate) == null
                    && !(candidate.Op.Name == "ldsfld" && IsStringEmpty(candidate))
                )
            )
            {
                string symbol = StaticField(access).Layout.Symbol;
                if (!staticSlots.ContainsKey(symbol))
                {
                    string slot = "static_storage" + staticSlots.Count;
                    staticSlots.Add(symbol, slot);
                    output.AppendLine($"  %{slot} = alloca ptr, align {pointerAlign}\n  store ptr null, ptr %{slot}");
                }
            }
        // One %ha_value_root list node per struct slot collected above; a method may have at most 4096.
        if (aggregateRoots.Count > 4096)
            throw new CompilationException("Aggregate root budget exceeded (4096)");
        for (int i = 0; i < aggregateRoots.Count; ++i)
            output.AppendLine(
                $"  %valueroot{i} = alloca %ha_value_root, align {pointerAlign}\n  store %ha_value_root zeroinitializer, ptr %valueroot{i}"
            );
        // Whether the function runs the static initialization of its declaring type before the first
        // instruction: the type has static storage, InitializeOnMethodEntry asks for it, and the method is not
        // the static constructor itself.
        bool needsInitialization =
            objects
            && outlinedFilter == null
            && InitializeOnMethodEntry(methodModel)
            && statics.TryGetValue(
                MethodOwner(metadata.GetMethodDefinition(methodModel.Handle).GetDeclaringType(), methodModel.Generic),
                out _
            )
            && metadata.GetString(metadata.GetMethodDefinition(methodModel.Handle).Name) != ".cctor";
        // ---- Registration with the runtime ----
        // Each registration returns a status; anything but 0 branches to the `fault` block, which traps.
        if (registerRoots)
        {
            output.AppendLine(
                $"  %registered = call i32 @ha_roots_push(ptr %ctx, ptr %rootframe, ptr %roots, {SizeType} {roots})"
            );
            output.AppendLine("  %registered_ok = icmp eq i32 %registered, 0");
            // The program entry also checks that the linked runtime has the ABI this code was generated for:
            // runtime ABI 5 for this pointer width and numeric ABI 1.
            if (methodModel.Symbol == "ha_entry")
            {
                output.AppendLine(
                    $"  %abi = load i32, ptr @ha_runtime_abi_5_ptr{pointerBits}\n  %abi_ok = icmp eq i32 %abi, 5\n  %numeric_abi = load i32, ptr @ha_numeric_abi_1\n  %numeric_ok = icmp eq i32 %numeric_abi, 1\n  %abi_ready = and i1 %abi_ok, %numeric_ok\n  %entry_ok = and i1 %abi_ready, %registered_ok\n  br i1 %entry_ok, label %eh_entry, label %fault"
                );
            }
            else
                output.AppendLine("  br i1 %registered_ok, label %eh_entry, label %fault");
            output.AppendLine("eh_entry:");
            // Attach the trace frame of this call to the root frame.
            if (stackTraceEnabled)
                output.AppendLine(
                    "  %trace_status = call i32 @ha_value_root_push(ptr %ctx, ptr %trace_root, ptr %rootframe, ptr %trace_frame, ptr @hex_trace_frame_type)\n  %trace_ok = icmp eq i32 %trace_status, 0\n  br i1 %trace_ok, label %trace_ready, label %fault\ntrace_ready:"
                );
            // Register every struct slot that contains references, with the descriptor of its type.
            for (int i = 0; i < aggregateRoots.Count; ++i)
            {
                var root = aggregateRoots[i];
                output.AppendLine(
                    $"  %vrstatus{i} = call i32 @ha_value_root_push(ptr %ctx, ptr %valueroot{i}, ptr %rootframe, ptr %{root.Slot}, ptr {TypeInfo(root.Type)})\n  %vrok{i} = icmp eq i32 %vrstatus{i}, 0\n  br i1 %vrok{i}, label %value_root_next{i}, label %fault\nvalue_root_next{i}:"
                );
            }
            // Register the exception frame with the search function of the method (@<symbol>_search) and the
            // environment.
            if (hasHandlers)
                output.AppendLine(
                    $"  %eh_registered = call i32 @ha_eh_push(ptr %ctx, ptr %ehframe, ptr %rootframe, ptr @{methodModel.Symbol}_search, ptr %environment)\n  %eh_registered_ok = icmp eq i32 %eh_registered, 0\n  br i1 %eh_registered_ok, label %eh_ready, label %fault\neh_ready:"
                );
            // A filter block starts with the exception as the only value on the evaluation stack.
            if (outlinedFilter != null)
                output.AppendLine("  store ptr %filter_exception, ptr %p0");
        }
        // Leave the entry block. A function entered with an exception already pending does not run its body: it
        // goes to eh_unhandled. Otherwise control goes to the static initialization or to the first instruction.
        if (objects)
        {
            output.AppendLine(
                "  %incoming_exception = call ptr @ha_exception_pending(ptr %ctx)\n  %incoming_clear = icmp eq ptr %incoming_exception, null"
            );
            if (borrowed)
            {
                // A precondition of this private managed ABI, checked at every
                // native boundary and maintained by explicit exceptional edges.
                output.AppendLine(
                    $"  call void @llvm.assume(i1 %incoming_clear)\n  br label %{(needsInitialization ? "eh_initialize" : "il" + firstOffset)}"
                );
            }
            else
                output.AppendLine(
                    $"  br i1 %incoming_clear, label %{(needsInitialization ? "eh_initialize" : "il" + firstOffset)}, label %eh_unhandled"
                );
        }
        else
            output.AppendLine($"  br label %{(needsInitialization ? "eh_initialize" : "il" + firstOffset)}");
        if (needsInitialization)
        {
            // Initialization is outside the method body and its own handlers.
            // @<layout symbol>_init runs the static constructor if needed and returns the static storage, which
            // is remembered in the cache slot when the body uses one. A pending exception after it leaves the
            // method through eh_unhandled.
            var staticLayout = statics[
                MethodOwner(metadata.GetMethodDefinition(methodModel.Handle).GetDeclaringType(), methodModel.Generic)
            ];
            output.AppendLine(
                $"eh_initialize:\n  %initialized_storage = call ptr @{staticLayout.Symbol}_init(ptr %ctx)\n{(staticSlots.TryGetValue(staticLayout.Symbol, out var entrySlot) ? $"  store ptr %initialized_storage, ptr %{entrySlot}\n" : "")}  %initialized_pending = call ptr @ha_exception_pending(ptr %ctx)\n  %initialized_ok = icmp eq ptr %initialized_pending, null\n  br i1 %initialized_ok, label %il0, label %eh_unhandled"
            );
        }

        // ---- Instruction loop ----
        // The counter behind the names of SSA temporaries (%v<n>) and of helper labels in this function.
        int temp = 0;
        // Emit every reachable instruction in IL order. The instructions of filter blocks are skipped in the
        // method itself, because they are emitted into the outlined filter functions.
        foreach (
            var instruction in methodModel.Instructions.Where(candidate =>
                body.Inputs.ContainsKey(candidate.Offset)
                && (outlinedFilter != null || exceptionModel.FilterAt(candidate.Offset) == null)
            )
        )
        {
            // The types on the evaluation stack before this instruction, bottom first. Pop and Push below keep
            // it in step with the values moved, so its count is the current stack depth.
            var stack = body.Inputs[instruction.Offset].ToList();
            // The name as System.Reflection.Emit spells it, e.g. "ldarg.0", "callvirt", "bne.un.s".
            string opcode = instruction.Op.Name!;
            // The debug location of the instruction: the line of the last sequence point at or before it, in
            // the innermost lexical block that contains it.
            var point = points.LastOrDefault(sequencePoint => sequencePoint.Offset <= instruction.Offset);
            int line = point.StartLine > 0 ? point.StartLine : firstLine;
            int activeScope = lexicalScopes
                .Where(lexicalScope =>
                    lexicalScope.Start <= instruction.Offset && instruction.Offset < lexicalScope.End
                )
                .OrderBy(lexicalScope => lexicalScope.End - lexicalScope.Start)
                .Select(lexicalScope => lexicalScope.Id)
                .DefaultIfEmpty(subprogram)
                .First();
            int location = AddDebug(
                $"!DILocation(line: {line}, column: {Math.Max(1, point.StartColumn)}, scope: !{activeScope})"
            );
            // The basic block of the instruction; branches to an IL offset target this label.
            output.AppendLine($"il{instruction.Offset}: ; IL_{instruction.Offset:x4} {opcode}");
            // Record where execution is: for stack traces, and for the handler search, which selects a handler
            // by the IL offset stored in the exception frame.
            if (stackTraceEnabled)
                output.AppendLine(
                    $"  store i32 {instruction.Offset}, ptr %trace_ip\n  store i32 {(points.Length > 0 ? line : 0)}, ptr %trace_line"
                );
            if (hasHandlers)
                output.AppendLine($"  store i32 {instruction.Offset}, ptr %eh_ip");
            // The local functions below are the vocabulary the opcode cases are written in. Each emits LLVM
            // instructions at the current position and returns the name of the SSA value that holds its result.
            //
            // Returns the name of an unused SSA temporary.
            string Fresh() => $"%v{temp++}";
            // Emits one LLVM instruction with the debug location of the current IL instruction attached.
            void Line(string text) => output.AppendLine($"  {text}, !dbg !{location}");
            UsbPointAt(output, methodModel.Symbol, source, line, location);
            // Loads a value of the given type from the slot %<slot>.
            string Load(string slot, CliType type)
            {
                string value = Fresh();
                Line($"{value} = load {type.Llvm}, ptr %{slot}, align {(type.IsReference ? pointerAlign : 4)}");
                return value;
            }
            // Stores a value into the slot %<slot>. For a byref it also stores the owner into the root slot
            // that belongs to the slot: %p<i> for the stack slot %b<i>, %<slot>_owner for an argument or local.
            void Store(string slot, CliType type, string value)
            {
                Line(
                    $"store {type.Llvm} {value}, ptr %{slot}, align {(type.IsReference || type.IsByRef ? pointerAlign : 4)}"
                );
                if (type.IsByRef)
                {
                    string owner = Fresh();
                    Line($"{owner} = extractvalue {{ ptr, ptr }} {value}, 1");
                    string ownerSlot = slot.StartsWith('b') ? "p" + slot[1..] : slot + "_owner";
                    Line($"store ptr {owner}, ptr %{ownerSlot}");
                }
            }
            // Builds the byref pair { address, owner }. The owner is the object that contains the address, or
            // "null" when no object has to be kept alive for it (the address of an argument, local or temporary).
            string ByRef(string address, string owner)
            {
                string pair = Fresh(),
                    result = Fresh();
                Line($"{pair} = insertvalue {{ ptr, ptr }} zeroinitializer, ptr {address}, 0");
                Line($"{result} = insertvalue {{ ptr, ptr }} {pair}, ptr {owner}, 1");
                return result;
            }
            // Extracts the address component of a byref pair.
            string RefAddress(string value)
            {
                string address = Fresh();
                Line($"{address} = extractvalue {{ ptr, ptr }} {value}, 0");
                return address;
            }
            // Extracts the owner component of a byref pair.
            string RefOwner(string value)
            {
                string owner = Fresh();
                Line($"{owner} = extractvalue {{ ptr, ptr }} {value}, 1");
                return owner;
            }
            // Pops the top of the evaluation stack: returns its verified type and the SSA value loaded from the
            // slot of that type at the top position.
            (CliType Type, string Value) Pop()
            {
                int index = stack.Count - 1;
                var type = stack[index];
                stack.RemoveAt(index);
                // A data handle (the ldtoken of a field with initial data) occupies no slot; its value is the
                // global constant that holds the bytes.
                if (type.Kind == TypeKind.DataHandle)
                    return (type, "@" + blobs[type.Token].Symbol);
                string slot =
                    type.Kind == TypeKind.ValueType ? $"aggregate{index}_{type.Symbol}" : type.StackPrefix + index;
                string value = Load(slot, type);
                // Clear what the popped position kept alive, so that the collector does not retain an object
                // through a stack position that is no longer in use: the reference, the owner of a byref, or
                // the references inside a struct.
                if (type.IsReference)
                    Store(slot, type, "null");
                if (type.IsByRef)
                    Line($"store ptr null, ptr %p{index}");
                if (type.Kind == TypeKind.ValueType)
                    Line($"store {type.Llvm} zeroinitializer, ptr %{slot}");
                return (type, value);
            }
            // Pushes a value: stores it into the slot of its type at the next stack position and records the
            // stack type (small integers widen to Int32, see CliType.StackType).
            void Push(CliType type, string value)
            {
                // A data handle is tracked by type only; see Pop.
                if (type.Kind == TypeKind.DataHandle)
                {
                    stack.Add(type);
                    return;
                }
                value = NormalizeStorageValue(type, value, Fresh, Line);
                Store(
                    type.Kind == TypeKind.ValueType
                        ? $"aggregate{stack.Count}_{type.Symbol}"
                        : type.StackPrefix + stack.Count,
                    type,
                    value
                );
                stack.Add(type.StackType);
            }
            // Branches to a failure block when the pointer is null and continues in a new block otherwise.
            // kind is the runtime exception kind to raise (HA_EX_* in the runtime header; the default 3 is
            // NullReferenceException). kind 0 is used after an allocating runtime call that returned null: the
            // failure block then calls ha_exception_raise_status, which derives the exception from the status
            // the runtime recorded, and `operation` is passed to it to tell the kinds of caller apart.
            void CheckNotNull(string value, int kind = 3, int operation = 0)
            {
                string ok = Fresh(),
                    label = "nonnull" + temp++;
                Line($"{ok} = icmp ne ptr {value}, null");
                Line($"br i1 {ok}, label %{label}, label %{flow!.Failure(instruction.Offset, kind, operation)}");
                output.AppendLine(label + ":");
            }
            // Raises exception kind 12 (InvalidOperationException) when the 32-bit value is negative.
            void CheckNonnegative(string value)
            {
                string ok = Fresh(),
                    label = "nonnegative" + temp++;
                Line($"{ok} = icmp sge i32 {value}, 0");
                Line($"br i1 {ok}, label %{label}, label %{flow!.Failure(instruction.Offset, 12)}");
                output.AppendLine(label + ":");
            }
            // Emitted after every call that can throw: if the runtime has a pending exception, branch to the
            // exception route of this instruction (handler search, then the handler or the exit of the method).
            void CheckPending()
            {
                if (!objects)
                    return;
                string pending = Fresh(),
                    ok = Fresh(),
                    label = "exception_clear" + temp++;
                Line($"{pending} = call ptr @ha_exception_pending(ptr %ctx)");
                Line($"{ok} = icmp eq ptr {pending}, null");
                Line($"br i1 {ok}, label %{label}, label %{flow!.Exceptional(instruction.Offset)}");
                output.AppendLine(label + ":");
            }
            // Reads the length of an array or string (both start with the %ha_sequence header; the length is
            // its field 1), with an optional null check, and fails if the stored length is negative.
            string ReadLength(string sequence, bool checkNull = true)
            {
                if (checkNull)
                    CheckNotNull(sequence);
                string address = Fresh(),
                    length = Fresh();
                Line($"{address} = getelementptr %ha_sequence, ptr {sequence}, i32 0, i32 1");
                Line($"{length} = load i32, ptr {address}, align 4");
                CheckNonnegative(length);
                return length;
            }
            // Returns the address of the first element of an array or string. The elements follow the header,
            // whose size is field 1 of the type descriptor (for a sequence type that field is the header size).
            string ArrayData(string sequence)
            {
                string info = Fresh(),
                    field = Fresh(),
                    size = Fresh(),
                    data = Fresh();
                Line($"{info} = load ptr, ptr {sequence}, align {pointerAlign}");
                Line($"{field} = getelementptr %ha_type_info, ptr {info}, i32 0, i32 1");
                Line($"{size} = load i32, ptr {field}, align 4");
                Line($"{data} = getelementptr i8, ptr {sequence}, i32 {size}");
                return data;
            }
            // Array indices and lengths are 32-bit. A 64-bit native integer operand is checked to be at most
            // Int32.MaxValue (unsigned compare, so negative values fail too) and truncated; any other operand is
            // returned unchanged. failureKind is the exception kind raised when the check fails.
            string BoundedArrayIndex(CliType type, string index, int failureKind)
            {
                if (!type.IsNativeInteger || type.Bits == 32)
                    return index;
                string valid = Fresh(),
                    label = "native_index" + temp++,
                    narrow = Fresh();
                Line($"{valid} = icmp ule i64 {index},2147483647");
                Line($"br i1 {valid},label %{label},label %{flow!.Failure(instruction.Offset, failureKind)}");
                output.AppendLine(label + ":");
                Line($"{narrow} = trunc i64 {index} to i32");
                return narrow;
            }
            // Returns the address of element `index` of an array or string after a bounds check; out of range
            // raises exception kind 4 (IndexOutOfRangeException). storage is the LLVM type of one element as it
            // is stored, which gives the element stride. indexType, when given, is the IL type of the index, so
            // that a 64-bit native index is narrowed first.
            string ElementAddress(
                string sequence,
                string index,
                string storage,
                bool checkNull = true,
                CliType? indexType = null
            )
            {
                string length = ReadLength(sequence, checkNull),
                    valid = Fresh(),
                    label = "indexvalid" + temp++;
                if (indexType != null)
                    index = BoundedArrayIndex(indexType, index, 4);
                // Unsigned comparison rejects negative Int32 indices as well.
                Line($"{valid} = icmp ult i32 {index}, {length}");
                Line($"br i1 {valid}, label %{label}, label %{flow!.Failure(instruction.Offset, 4)}");
                output.AppendLine(label + ":");
                string data = ArrayData(sequence),
                    address = Fresh();
                Line($"{address} = getelementptr {storage}, ptr {data}, i32 {index}");
                return address;
            }
            // Emits a call of a method (managed, raw native or marshalled native) with the given argument
            // values in IL order, followed by the pending-exception check. Returns the SSA name of the result,
            // or an empty string for a void method.
            string Call(MethodModel target, IReadOnlyList<string> values)
            {
                // Pop has consumed IL operands, but callees (including native GC
                // hooks) may collect before returning. Keep their owners rooted.
                var retained = new List<int>();
                if (objects && registerRoots)
                    for (int j = 0; j < target.Arguments.Length; j++)
                    {
                        var argumentType = target.Arguments[j];
                        if (argumentType.IsReference || argumentType.IsByRef)
                        {
                            string owner = argumentType.IsByRef ? RefOwner(values[j]) : values[j];
                            Line($"store ptr {owner}, ptr %callroot{j}");
                            retained.Add(j);
                        }
                    }
                var actualValues = values.ToArray();
                // A native method that is not marshalled is called directly: it gets no context parameter, its
                // parameter types are the native ones (NativeType), and managed arguments are converted here.
                bool rawNative = target.Native && !target.Marshalled;
                // An array argument is passed as a pointer to its first element; null is a NullReferenceException.
                if (rawNative)
                    for (int j = 0; j < target.Arguments.Length; j++)
                        if (target.Arguments[j].Kind == TypeKind.Array)
                        {
                            CheckNotNull(actualValues[j]);
                            actualValues[j] = ArrayData(actualValues[j]);
                        }
                // A byref argument is passed as its bare address. When it refers to a 64-bit value, the address
                // must be a multiple of 8; otherwise exception kind 6 (ArgumentException) is raised.
                if (rawNative)
                    for (int j = 0; j < target.Arguments.Length; j++)
                        if (target.Arguments[j].IsByRef)
                        {
                            actualValues[j] = RefAddress(actualValues[j]);
                            if (target.Arguments[j].Element!.Bits == 64)
                            {
                                string address = Fresh(),
                                    alignment = Fresh(),
                                    valid = Fresh(),
                                    label = "native_aligned" + temp++;
                                Line($"{address} = ptrtoint ptr {actualValues[j]} to {SizeType}");
                                Line($"{alignment} = and {SizeType} {address}, 7");
                                Line($"{valid} = icmp eq {SizeType} {alignment}, 0");
                                Line($"br i1 {valid}, label %{label}, label %{flow!.Failure(instruction.Offset, 6)}");
                                output.AppendLine(label + ":");
                            }
                        }
                var args = target
                    .Arguments.Zip(actualValues, (type, value) =>
                        $"{(rawNative ? NativeType(type) : type.Llvm)} {value}"
                    )
                    .ToList();
                if (objects && !rawNative)
                    args.Insert(0, "ptr %ctx");
                // The function to call: for callvirt on a virtual method with an object receiver, the dispatch
                // function @<symbol>_dispatch that selects the override by the receiver's type; otherwise the
                // method itself; for a marshalled native method, the symbol that MarshalImportName gives.
                string symbol =
                    instruction.Op == System.Reflection.Emit.OpCodes.Callvirt
                    && IsVirtual(target)
                    && !target.Arguments[0].IsByRef
                        ? target.Symbol + "_dispatch"
                        : target.Symbol;
                if (target.Marshalled)
                    symbol = MarshalImportName(target);
                string call = $"call {target.Signature.ReturnType.Llvm} @{symbol}({string.Join(", ", args)})";
                string result = target.Signature.ReturnType == CliType.Void ? "" : Fresh();
                Line(result.Length == 0 ? call : $"{result} = {call}");
                CheckPending();
                foreach (int j in retained)
                    Line($"store ptr null, ptr %callroot{j}");
                return result;
            }
            // ---- Opcode cases ----
            // terminated: the case ended the block with its own terminator (ret, br, switch). Otherwise the
            // fall-through branch to the next instruction is added after the chain.
            bool terminated = false;
            // ldarga, ldloca: the address of an argument or local. The slot is in the frame, so the byref has
            // no owner.
            if (opcode.StartsWith("ldarga") || opcode.StartsWith("ldloca"))
            {
                bool isArgument = opcode.StartsWith("ldarga");
                int variableIndex = VariableIndex(instruction, isArgument ? "ldarga" : "ldloca");
                var type = isArgument ? methodModel.Arguments[variableIndex] : methodModel.Locals[variableIndex];
                Push(
                    new(TypeKind.ByRef, Element: type),
                    ByRef("%" + (isArgument ? "arg" : "l") + variableIndex, "null")
                );
            }
            // ldind.*, stind.*, ldobj, stobj, initobj: read, write or zero the value a byref points to. The
            // type of the value comes from the verified byref type, not from the opcode suffix.
            else if (
                opcode.StartsWith("ldind")
                || opcode.StartsWith("stind")
                || opcode is "ldobj" or "stobj" or "initobj"
            )
            {
                bool store = opcode.StartsWith("st") || opcode == "initobj";
                var value = store && opcode != "initobj" ? Pop() : default;
                var pointer = Pop();
                string address = RefAddress(pointer.Value);
                var element = pointer.Type.Element!;
                // bytes: the size of the value in memory. storage: its LLVM type in memory. Integers narrower
                // than 32 bits are i8/i16 in memory but i32 on the evaluation stack, so a store truncates and a
                // load sign- or zero-extends according to the signedness of the type.
                int bytes = element.IsReference
                    ? pointerAlign
                    : element.Kind switch
                    {
                        TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean => 1,
                        TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16 => 2,
                        _ => element.Bits / 8,
                    };
                string storage =
                    element.Kind == TypeKind.ValueType || element.IsFloat ? element.Llvm
                    : element.IsReference ? "ptr"
                    : "i" + (bytes * 8);
                if (store)
                {
                    string data = opcode == "initobj" ? element.Zero : value.Value;
                    if (opcode != "initobj" && bytes < 4 && !element.IsReference)
                    {
                        string small = Fresh();
                        Line($"{small} = trunc i32 {data} to {storage}");
                        data = small;
                    }
                    Line($"store {storage} {data}, ptr {address}, align {Math.Min(pointerAlign, bytes)}");
                }
                else
                {
                    string data = Fresh();
                    Line($"{data} = load {storage}, ptr {address}, align {Math.Min(pointerAlign, bytes)}");
                    if (bytes < 4 && !element.IsReference)
                    {
                        string expanded = Fresh();
                        Line(
                            $"{expanded} = {(element.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} {storage} {data} to i32"
                        );
                        data = expanded;
                    }
                    Push(element, data);
                }
            }
            // ldelema: the address of an array element, as a byref owned by the array.
            else if (opcode == "ldelema")
            {
                var index = Pop();
                var array = Pop();
                var element = array.Type.Element!;
                string storage = ElementStorage(element);
                string address = ElementAddress(array.Value, index.Value, storage, indexType: index.Type);
                // Array covariance: a writable address into an array of references is only handed out when the
                // array object has exactly the static array type, since a write through the byref is not
                // type-checked. Otherwise ha_array_mismatch raises the exception. The check is omitted when the
                // instruction carries the readonly. prefix.
                if (element.IsReference && !ReadOnlyArrayAddress(methodModel, instruction))
                {
                    string exact = Fresh(),
                        ok = Fresh(),
                        label = "array_exact" + temp++,
                        bad = "array_mismatch" + temp++;
                    Line($"{exact} = call i32 @ha_object_type_equals(ptr {array.Value}, ptr {TypeInfo(array.Type)})");
                    Line($"{ok} = icmp ne i32 {exact}, 0");
                    Line($"br i1 {ok}, label %{label}, label %{bad}");
                    output.AppendLine(bad + ":");
                    Line("call void @ha_array_mismatch(ptr %ctx)");
                    Line($"br label %{flow!.Exceptional(instruction.Offset)}");
                    output.AppendLine(label + ":");
                }
                Push(new(TypeKind.ByRef, Element: element), ByRef(address, array.Value));
            }
            // ldftn, ldvirtftn: a method pointer, consumed by a delegate constructor. The stack type carries
            // the method's metadata row number in Token, so the delegate_new intrinsic can find the method.
            else if (opcode is "ldftn" or "ldvirtftn")
            {
                var method = Target(instruction);
                string pointer = "@" + DelegatePointerSymbol(method);
                // ldvirtftn on a virtual method: @<symbol>_delegate_resolve returns the function for the
                // override that the receiver object selects.
                if (opcode == "ldvirtftn")
                {
                    var receiver = Pop();
                    CheckNotNull(receiver.Value);
                    if (IsVirtual(method) && !method.Arguments[0].IsByRef)
                    {
                        pointer = Fresh();
                        Line($"{pointer} = call ptr @{method.Symbol}_delegate_resolve(ptr %ctx,ptr {receiver.Value})");
                        CheckPending();
                    }
                }
                Push(
                    new(
                        TypeKind.MethodHandle,
                        Token: System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(method.Identity)
                    ),
                    pointer
                );
            }
            // ldc.r4, ldc.r8: a floating-point constant, written in LLVM's hexadecimal form, which is the bit
            // pattern of a double. A float constant is therefore first converted to the double of equal value.
            else if (opcode is "ldc.r4" or "ldc.r8")
            {
                var type = opcode == "ldc.r4" ? CliType.Single : CliType.Double;
                long bits =
                    opcode == "ldc.r4"
                        ? BitConverter.DoubleToInt64Bits(BitConverter.Int32BitsToSingle((int)instruction.WideOperand))
                        : instruction.WideOperand;
                Push(type, "0x" + unchecked((ulong)bits).ToString("X16"));
            }
            // ldc.i8: a 64-bit integer constant.
            else if (opcode == "ldc.i8")
                Push(
                    CliType.Int64,
                    instruction.WideOperand.ToString(System.Globalization.CultureInfo.InvariantCulture)
                );
            // ldc.i4 and its short forms: ldc.i4.m1 is -1, ldc.i4.0 to ldc.i4.8 carry the value in the opcode
            // name, ldc.i4 and ldc.i4.s carry an operand.
            else if (opcode.StartsWith("ldc.i4"))
            {
                int value =
                    opcode == "ldc.i4.m1" ? -1
                    : opcode.Length == 8 && char.IsDigit(opcode[^1]) ? opcode[^1] - '0'
                    : instruction.Operand;
                Push(CliType.Int32, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            else if (opcode == "ldnull")
                Push(CliType.Null, "null");
            // ldtoken: either the handle of a field with initial data (consumed by the "initialize" intrinsic;
            // tracked by type only, see Pop) or a type token, whose value is obtained by calling the factory
            // method that TypeTokenFactory supplies, with the numeric id of the type.
            else if (opcode == "ldtoken")
            {
                var tokenType = DataToken(instruction);
                if (tokenType.Kind == TypeKind.DataHandle)
                    Push(tokenType, "");
                else
                {
                    var factory = TypeTokenFactory(instruction);
                    string value = Call(
                        factory.Factory,
                        [factory.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]
                    );
                    Push(tokenType, value);
                }
            }
            // An instruction that NativeIntegerConstant recognizes as a native integer constant is emitted as
            // that constant.
            else if (objects && NativeIntegerConstant(instruction) is { } nativeConstant)
                Push(nativeConstant.Type, nativeConstant.Value);
            // ldstr, and a load of String.Empty: ha_string_literal returns the string object for a UTF-16
            // constant of the module. A null result is reported through ha_exception_raise_status.
            else if (opcode == "ldstr" || (opcode == "ldsfld" && IsStringEmpty(instruction)))
            {
                string text = opcode == "ldstr" ? Literal(instruction) : "";
                string value = Fresh();
                Line($"{value} = call ptr @ha_string_literal(ptr %ctx, ptr @{literals[text]}, i32 {text.Length})");
                CheckNotNull(value, 0);
                Push(CliType.String, value);
            }
            // ldsfld, stsfld, ldsflda: static fields. The statics of a class are the fields of one storage
            // object, which @<layout symbol>_init returns after making sure the class is initialized.
            else if (opcode is "ldsfld" or "stsfld" or "ldsflda")
            {
                var field = StaticField(instruction);
                string storage = Fresh(),
                    address = Fresh();
                // With a cache slot: ask the runtime only if the slot is still null in this call, then use the
                // cached pointer. Without one: ask every time.
                if (staticSlots.TryGetValue(field.Layout.Symbol, out var storageSlot))
                {
                    string known = Fresh(),
                        have = Fresh(),
                        asked = Fresh(),
                        ask = "static_ask" + temp++,
                        ready = "static_ready" + temp++;
                    Line($"{known} = load ptr, ptr %{storageSlot}");
                    Line($"{have} = icmp ne ptr {known}, null");
                    Line($"br i1 {have}, label %{ready}, label %{ask}");
                    output.AppendLine(ask + ":");
                    Line($"{asked} = call ptr @{field.Layout.Symbol}_init(ptr %ctx)");
                    CheckPending();
                    Line($"store ptr {asked}, ptr %{storageSlot}");
                    Line($"br label %{ready}");
                    output.AppendLine(ready + ":");
                    Line($"{storage} = load ptr, ptr %{storageSlot}");
                }
                else
                {
                    Line($"{storage} = call ptr @{field.Layout.Symbol}_init(ptr %ctx)");
                    CheckPending();
                }
                // The value to store is popped after the initialization call; until then it remains in its
                // evaluation-stack slot. The byref made by ldsflda has the storage object as its owner.
                var value = opcode == "stsfld" ? Pop() : default;
                Line($"{address} = getelementptr %{field.Layout.Symbol}, ptr {storage}, i32 0, i32 {field.Index}");
                if (opcode == "stsfld")
                    Line($"store {field.Type.Llvm} {value.Value}, ptr {address}");
                else if (opcode == "ldsflda")
                    Push(new(TypeKind.ByRef, Element: field.Type), ByRef(address, storage));
                else
                {
                    string loaded = Fresh();
                    Line($"{loaded} = load {field.Type.Llvm}, ptr {address}");
                    Push(field.Type, loaded);
                }
            }
            // newarr: ha_array_new allocates an array from the descriptor of the array type. A 64-bit length
            // outside the Int32 range raises kind 9 (OverflowException); a null result is turned into an
            // exception by ha_exception_raise_status with operation 1.
            else if (opcode == "newarr")
            {
                var type = NewArrayType(instruction);
                var operand = Pop();
                string length = BoundedArrayIndex(operand.Type, operand.Value, 9),
                    value = Fresh();
                Line($"{value} = call ptr @ha_array_new(ptr %ctx, ptr @{arrays[type]}, i32 {length})");
                CheckNotNull(value, 0, 1);
                Push(type, value);
            }
            else if (opcode == "ldlen")
            {
                var array = Pop();
                Push(CliType.Int32, ReadLength(array.Value));
            }
            // ldelem.*, stelem.*: read or write an array element, with null and bounds checks. As with ldind,
            // elements narrower than 32 bits are truncated on store and extended on load.
            else if (opcode.StartsWith("ldelem") || opcode.StartsWith("stelem"))
            {
                bool store = opcode.StartsWith("stelem");
                var value = store ? Pop() : default;
                var index = Pop();
                var array = Pop();
                var element = ArrayElement(array.Type, instruction);
                // bytes is used for the alignment of the access and to detect small integers.
                int bytes = element.Kind == TypeKind.ValueType ? pointerAlign : ElementBytes(element);
                string storage = ElementStorage(element);
                string address = ElementAddress(array.Value, index.Value, storage, indexType: index.Type);
                if (store)
                {
                    // Array covariance: the runtime checks that the object may be stored in this array and
                    // leaves an exception pending if not.
                    if (element.IsReference)
                    {
                        Line($"call void @ha_array_store_check(ptr %ctx, ptr {array.Value}, ptr {value.Value})");
                        CheckPending();
                    }
                    string data = value.Value;
                    if (!element.IsReference && element.Kind != TypeKind.ValueType && bytes < 4)
                    {
                        data = Fresh();
                        Line($"{data} = trunc i32 {value.Value} to {storage}");
                    }
                    Line($"store {storage} {data}, ptr {address}, align {Math.Min(pointerAlign, bytes)}");
                }
                else
                {
                    string data = Fresh();
                    Line($"{data} = load {storage}, ptr {address}, align {Math.Min(pointerAlign, bytes)}");
                    if (!element.IsReference && element.Kind != TypeKind.ValueType && bytes < 4)
                    {
                        string expanded = Fresh();
                        Line(
                            $"{expanded} = {(element.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} {storage} {data} to i32"
                        );
                        data = expanded;
                    }
                    Push(element, data);
                }
            }
            // ldarg, ldloc, stloc, starg in all their forms: copy between a variable slot and the stack.
            // VariableIndex takes the index from the short opcode name or from the operand.
            else if (LoadArg(opcode))
            {
                int variableIndex = VariableIndex(instruction, "ldarg");
                Push(
                    methodModel.Arguments[variableIndex],
                    Load($"arg{variableIndex}", methodModel.Arguments[variableIndex])
                );
            }
            else if (LoadLocal(opcode))
            {
                int variableIndex = VariableIndex(instruction, "ldloc");
                Push(methodModel.Locals[variableIndex], Load($"l{variableIndex}", methodModel.Locals[variableIndex]));
            }
            else if (StoreLocal(opcode))
            {
                var value = Pop();
                Store($"l{VariableIndex(instruction, "stloc")}", value.Type, value.Value);
            }
            else if (StoreArg(opcode))
            {
                var value = Pop();
                Store($"arg{VariableIndex(instruction, "starg")}", value.Type, value.Value);
            }
            // Arithmetic, bitwise, comparison and conversion opcodes are emitted by EmitNumeric, which is given
            // the stack helpers and a way to open a label and to obtain a failure block for an exception kind.
            else if (NumericInstruction(opcode))
                EmitNumeric(
                    instruction,
                    Pop,
                    Push,
                    Line,
                    Fresh,
                    label => output.AppendLine(label + ":"),
                    kind => flow!.Failure(instruction.Offset, kind)
                );
            else if (opcode == "dup")
            {
                var top = Pop();
                Push(top.Type, top.Value);
                Push(top.Type, top.Value);
            }
            else if (opcode == "pop")
                Pop();
            // ldfld, stfld, ldflda: instance fields. The receiver (`owner`) is an object reference, a byref to
            // a struct, or, for ldfld only, a struct value on the stack.
            else if (opcode is "ldfld" or "stfld" or "ldflda")
            {
                var field = Field(instruction);
                var value = opcode == "stfld" ? Pop() : default;
                var owner = Pop();
                // A struct value: take the field out of the aggregate; there is no address to check or write to.
                if (owner.Type.Kind == TypeKind.ValueType)
                {
                    if (opcode != "ldfld")
                        throw new CompilationException("Struct field mutation requires byref");
                    string extracted = Fresh();
                    Line($"{extracted} = extractvalue {owner.Type.Llvm} {owner.Value}, {field.Index}");
                    Push(field.Type, extracted);
                    Line($"br label %il{instruction.Next}");
                    continue;
                }
                // Otherwise address the field inside the object or the referenced struct. The byref produced by
                // ldflda keeps the object alive: the object itself, or the owner of the byref it was reached by.
                string receiver = owner.Type.IsByRef ? RefAddress(owner.Value) : owner.Value;
                CheckNotNull(receiver);
                string address = Fresh();
                Line($"{address} = getelementptr %{field.Owner.Symbol}, ptr {receiver}, i32 0, i32 {field.Index}");
                if (opcode == "stfld")
                    Line(
                        $"store {field.Type.Llvm} {value.Value}, ptr {address}, align {(field.Type.IsReference ? pointerAlign : 4)}"
                    );
                else if (opcode == "ldflda")
                    Push(
                        new(TypeKind.ByRef, Element: field.Type),
                        ByRef(address, owner.Type.IsByRef ? RefOwner(owner.Value) : owner.Value)
                    );
                else
                {
                    string loaded = Fresh();
                    Line(
                        $"{loaded} = load {field.Type.Llvm}, ptr {address}, align {(field.Type.IsReference ? pointerAlign : 4)}"
                    );
                    Push(field.Type, loaded);
                }
            }
            // call, callvirt, newobj that is not compiled as a call of a managed method (an intrinsic, see
            // RuntimeIntrinsic in Sequences.cs). Intrinsic(ins) describes it: Arguments and Result are the types
            // popped and pushed, Runtime is the function to call by default, and Special names a case that needs
            // its own argument list, inline code or checks. The block below is, in order: pop the arguments;
            // cases emitted fully inline (which `continue`); cases that only rewrite `args` for the runtime
            // call; the selection of the code that produces `result`; the checks on the result; the push.
            else if (opcode is "call" or "callvirt" or "newobj" && Intrinsic(instruction) is { } intrinsic)
            {
                // For a delegate constructor, the method whose pointer ldftn left on top of the stack, found
                // through the row number stored in the stack type.
                var callbackMethod =
                    intrinsic.Special == "delegate_new"
                        ? methods[
                            System.Reflection.Metadata.Ecma335.MetadataTokens.MethodDefinitionHandle(stack[^1].Token)
                        ]
                        : null;
                // The SSA values of the arguments in IL order (popped last to first).
                var values = new string[intrinsic.Arguments.Length];
                // "initialize" is array initialization from a data blob; the blob is identified by the data
                // handle on top of the stack, remembered here for its length.
                CliType? dataHandle = intrinsic.Special == "initialize" ? stack[^1] : null;
                for (int j = values.Length - 1; j >= 0; --j)
                    values[j] = Pop().Value;
                // Constrained boxing can collect after Pop cleared the IL roots.
                var constrainedRoots = new List<int>();
                if (intrinsic.Special == "constrained_box" && registerRoots)
                    for (int j = 0; j < values.Length; j++)
                    {
                        var type = intrinsic.Arguments[j];
                        if (type.IsReference || type.IsByRef)
                        {
                            Line($"store ptr {(type.IsByRef ? RefOwner(values[j]) : values[j])}, ptr %callroot{j}");
                            constrainedRoots.Add(j);
                        }
                    }
                // An instance intrinsic throws NullReferenceException on a null receiver. The Special cases
                // excluded here are not checked at this point; several of them take the receiver as a byref and
                // check its address in their own code below.
                if (
                    intrinsic.Receiver
                    && intrinsic.Special
                        is not (
                            "bool_string"
                            or "char_string"
                            or "integer_string"
                            or "enum_string"
                            or "nullable_instance"
                            or "scalar_string"
                            or "type_metadata_known"
                            or "primitive_equals"
                            or "primitive_compare"
                        )
                    && !intrinsic.Special.StartsWith("constrained_")
                    && !intrinsic.Special.StartsWith("native_")
                )
                    CheckNotNull(values[0]);
                // Interlocked operations on an Int32 location, emitted inline as LLVM atomic instructions with
                // sequentially consistent ordering.
                if (intrinsic.Special.StartsWith("interlocked_"))
                {
                    string address = RefAddress(values[0]);
                    CheckNotNull(address);
                    string atomicResult = Fresh();
                    // CompareExchange(ref location, value, comparand): cmpxchg takes the comparand first and
                    // yields { previous value, success }; the method returns the previous value.
                    if (intrinsic.Special == "interlocked_CompareExchange")
                    {
                        string pair = Fresh();
                        Line(
                            $"{pair} = cmpxchg ptr {address}, i32 {values[2]}, i32 {values[1]} seq_cst seq_cst, align 4"
                        );
                        Line($"{atomicResult} = extractvalue {{ i32, i1 }} {pair}, 0");
                    }
                    // Increment, Decrement and the remaining operation, which exchanges the value. atomicrmw
                    // yields the previous value; Increment and Decrement return the updated one, so 1 is
                    // applied to the result once more.
                    else
                    {
                        bool increment = intrinsic.Special == "interlocked_Increment",
                            decrement = intrinsic.Special == "interlocked_Decrement";
                        Line(
                            $"{atomicResult} = atomicrmw {(increment ? "add" : decrement ? "sub" : "xchg")} ptr {address}, i32 {(increment || decrement ? "1" : values[1])} seq_cst, align 4"
                        );
                        if (increment || decrement)
                        {
                            string updated = Fresh();
                            Line($"{updated} = {(increment ? "add" : "sub")} i32 {atomicResult}, 1");
                            atomicResult = updated;
                        }
                    }
                    Push(CliType.Int32, atomicResult);
                    Line($"br label %il{instruction.Next}");
                    continue;
                }
                // Equals and CompareTo of a primitive type, called on a byref receiver with a value of the same
                // type, emitted inline. `left` is loaded through the receiver, `right` is the argument.
                if (intrinsic.Special is "primitive_equals" or "primitive_compare")
                {
                    var type = intrinsic.Arguments[0].Element!;
                    string address = RefAddress(values[0]);
                    CheckNotNull(address);
                    string left = Fresh();
                    // width: the in-memory width in bits of an 8- or 16-bit integer, or 0 when the value is
                    // stored in its stack-sized LLVM type. A narrow value is extended to i32 after the load.
                    int width =
                        type.Kind is TypeKind.Byte or TypeKind.SByte ? 8
                        : type.Kind is TypeKind.Int16 or TypeKind.UInt16 ? 16
                        : 0;
                    Line($"{left} = load {(width == 0 ? type.Llvm : "i" + width)},ptr {address},align 1");
                    if (width != 0)
                    {
                        string extended = Fresh();
                        Line(
                            $"{extended} = {(type.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} i{width} {left} to i32"
                        );
                        left = extended;
                    }
                    left = NormalizeStorageValue(type, left, Fresh, Line);
                    string right = NormalizeStorageValue(type, values[1], Fresh, Line);
                    string same = Fresh();
                    Line($"{same} = {(type.IsFloat ? "fcmp oeq" : "icmp eq")} {type.Llvm} {left},{right}");
                    // `fcmp uno x, x` is true only for NaN. For these two methods NaN equals NaN, unlike the ==
                    // operator.
                    string? leftIsNan = null,
                        rightIsNan = null;
                    if (type.IsFloat)
                    {
                        leftIsNan = Fresh();
                        rightIsNan = Fresh();
                        string both = Fresh(),
                            equal = Fresh();
                        Line($"{leftIsNan} = fcmp uno {type.Llvm} {left},{left}");
                        Line($"{rightIsNan} = fcmp uno {type.Llvm} {right},{right}");
                        Line($"{both} = and i1 {leftIsNan},{rightIsNan}");
                        Line($"{equal} = or i1 {same},{both}");
                        same = equal;
                    }
                    string comparisonResult = Fresh();
                    if (intrinsic.Special == "primitive_equals")
                        Line($"{comparisonResult} = zext i1 {same} to i32");
                    // CompareTo: 0 when equal, -1 when less, 1 otherwise. The comparison is unsigned for the
                    // unsigned integer types listed, and a NaN orders below every number.
                    else
                    {
                        string less = Fresh();
                        Line(
                            $"{less} = {(type.IsFloat ? "fcmp olt" : (type.Kind is TypeKind.Byte or TypeKind.UInt16 or TypeKind.UInt32 or TypeKind.UInt64) ? "icmp ult" : "icmp slt")} {type.Llvm} {left},{right}"
                        );
                        if (type.IsFloat)
                        {
                            string rightNotNan = Fresh(),
                                leftOnlyNan = Fresh(),
                                ordered = Fresh();
                            Line($"{rightNotNan} = xor i1 {rightIsNan},true");
                            Line($"{leftOnlyNan} = and i1 {leftIsNan},{rightNotNan}");
                            Line($"{ordered} = or i1 {less},{leftOnlyNan}");
                            less = ordered;
                        }
                        string unequal = Fresh();
                        Line($"{unequal} = select i1 {less},i32 -1,i32 1");
                        Line($"{comparisonResult} = select i1 {same},i32 0,i32 {unequal}");
                    }
                    Push(intrinsic.Result, comparisonResult);
                    Line($"br label %il{instruction.Next}");
                    continue;
                }
                // A string built from a null array raises kind 7 (ArgumentNullException).
                if (intrinsic.Runtime is "ha_string_from_array" or "ha_string_from_chars")
                    CheckNotNull(values[0], 7);
                // The argument list of the runtime call. By default the context followed by the IL arguments
                // unchanged; the Special cases below replace or extend it.
                var args = intrinsic.Arguments.Zip(values, (type, value) => $"{type.Llvm} {value}").ToList();
                args.Insert(0, "ptr %ctx");
                // Boolean.ToString on a byref receiver: pass the characters and the length of the literal
                // "True" (4) or "False" (5), chosen by the byte read through the receiver.
                if (intrinsic.Special == "bool_string")
                {
                    string address = RefAddress(values[0]);
                    CheckNotNull(address);
                    string value = Fresh(),
                        truth = Fresh(),
                        chars = Fresh(),
                        length = Fresh();
                    Line($"{value} = load i8,ptr {address},align 1");
                    Line($"{truth} = icmp ne i8 {value},0");
                    Line($"{chars} = select i1 {truth},ptr @{literals["True"]},ptr @{literals["False"]}");
                    Line($"{length} = select i1 {truth},i32 4,i32 5");
                    args = ["ptr %ctx", "ptr " + chars, "i32 " + length];
                }
                // A one-character string: pass the character (read through a byref receiver, or given by value in
                // the char_string_value form) and the constant 1 to the runtime function of the intrinsic.
                if (intrinsic.Special == "char_string")
                {
                    string address = RefAddress(values[0]);
                    CheckNotNull(address);
                    string narrow = Fresh(),
                        value = Fresh();
                    Line($"{narrow} = load i16,ptr {address},align 1");
                    Line($"{value} = zext i16 {narrow} to i32");
                    args = ["ptr %ctx", "i32 " + value, "i32 1"];
                }
                if (intrinsic.Special == "char_string_value")
                    args = ["ptr %ctx", "i32 " + values[0], "i32 1"];
                // Delegate constructor: ha_delegate_new(ctx, delegate type descriptor, target object, method
                // pointer, number of parameters of the delegate signature, 1 when the method is static).
                if (intrinsic.Special == "delegate_new")
                    args =
                    [
                        "ptr %ctx",
                        "ptr " + TypeInfo(intrinsic.Result),
                        "ptr " + values[0],
                        "ptr " + values[1],
                        "i32 " + DelegateSignature(intrinsic.Result).Parameters.Length,
                        "i32 " + (callbackMethod!.IsStatic ? 1 : 0),
                    ];
                // ToString of an integer on a byref receiver: load the number (extending 8- and 16-bit ones to
                // i32) and pass it by value. A UInt32 is zero-extended and passed as i64.
                if (intrinsic.Special == "integer_string")
                {
                    var type = intrinsic.Arguments[0].Element!;
                    string address = RefAddress(values[0]);
                    CheckNotNull(address);
                    int width =
                        type.Kind is TypeKind.Byte or TypeKind.SByte ? 8
                        : type.Kind is TypeKind.Int16 or TypeKind.UInt16 ? 16
                        : 0;
                    string number = Fresh();
                    Line(
                        $"{number} = load {(width == 0 ? type.Llvm : "i" + width)},ptr {address},align {(width == 0 ? 4 : 1)}"
                    );
                    if (width != 0)
                    {
                        string extended = Fresh();
                        Line(
                            $"{extended} = {(type.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} i{width} {number} to i32"
                        );
                        number = extended;
                    }
                    if (type == CliType.UInt32)
                    {
                        string wide = Fresh();
                        Line($"{wide} = zext i32 {number} to i64");
                        number = wide;
                    }
                    args = ["ptr %ctx", (type == CliType.UInt32 ? "i64" : type.Llvm) + " " + number];
                }
                // GetType() through a constrained call on a value type (see ObjectTypes.cs): the type is known at
                // compile time, so the helper named in the intrinsic is called with the type metadata id that the
                // intrinsic carries in its ExceptionKind field. For a Nullable<T> receiver without a value
                // (hasValue field is 0), NullReferenceException is raised.
                if (intrinsic.Special == "type_metadata_known")
                {
                    var type = intrinsic.Arguments[0].Element!;
                    string address = RefAddress(values[0]);
                    CheckNotNull(address);
                    if (NullableElement(type) != null)
                    {
                        int hasValueIndex = Layout(type)
                            .Fields.Single(layoutField => layoutField.Name == "hasValue")
                            .Index;
                        string field = Fresh(),
                            present = Fresh(),
                            ok = Fresh(),
                            label = "nullable_type" + temp++;
                        Line($"{field} = getelementptr {type.Llvm},ptr {address},i32 0,i32 {hasValueIndex}");
                        Line($"{present} = load i32,ptr {field},align 4");
                        Line($"{ok} = icmp ne i32 {present},0");
                        Line($"br i1 {ok},label %{label},label %{flow!.Failure(instruction.Offset, 3)}");
                        output.AppendLine(label + ":");
                    }
                    args = ["ptr %ctx", "i32 " + intrinsic.ExceptionKind];
                }
                // ToString of a scalar on a byref receiver, with an optional second argument (null when the
                // call has none): load the value and pass it by value.
                if (intrinsic.Special == "scalar_string")
                {
                    var type = intrinsic.Arguments[0].Element!;
                    string address = RefAddress(values[0]);
                    CheckNotNull(address);
                    string number = Fresh();
                    int width =
                        type.Kind is TypeKind.Byte or TypeKind.SByte ? 8
                        : type.Kind is TypeKind.Int16 or TypeKind.UInt16 ? 16
                        : 0;
                    Line(
                        $"{number} = load {(width == 0 ? type.Llvm : "i" + width)},ptr {address},align {(width == 0 ? 4 : 1)}"
                    );
                    if (width != 0)
                    {
                        string extended = Fresh();
                        Line(
                            $"{extended} = {(type.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} i{width} {number} to i32"
                        );
                        number = extended;
                    }
                    args = ["ptr %ctx", type.Llvm + " " + number, "ptr " + (values.Length > 1 ? values[1] : "null")];
                }
                // Object.Equals, GetHashCode or ToString through a constrained call (see ConstrainedObjects.cs):
                // the receiver is a byref to a value of the constraint type. constrained_local calls the value
                // type's own implementation and keeps the default arguments, byref included. In the other forms
                // the receiver is replaced by an object: `payload` is what the byref points to, and `instance`
                // is the object passed.
                if (intrinsic.Special.StartsWith("constrained_") && intrinsic.Special != "constrained_enum_hasflag")
                {
                    var receiver = intrinsic.Arguments[0].Element!;
                    string address = RefAddress(values[0]);
                    CheckNotNull(address);
                    if (intrinsic.Special != "constrained_local")
                    {
                        string payload = Fresh();
                        Line($"{payload} = load {receiver.Llvm}, ptr {address}, align {pointerAlign}");
                        string instance = payload;
                        // constrained_box: the receiver is a value type; allocate its box, keep it in %newroot
                        // during the call, and copy the value into the payload field (field 1) of the box.
                        // Otherwise the loaded payload is itself the object reference and must not be null.
                        if (intrinsic.Special == "constrained_box")
                        {
                            instance = Fresh();
                            Line($"{instance} = call ptr @ha_alloc(ptr %ctx, ptr @{BoxSymbol(receiver)}_info)");
                            CheckNotNull(instance, 0);
                            Line($"store ptr {instance}, ptr %newroot");
                            string target = Fresh();
                            Line($"{target} = getelementptr %{BoxSymbol(receiver)}, ptr {instance}, i32 0, i32 1");
                            Line($"store {receiver.Llvm} {payload}, ptr {target}, align {pointerAlign}");
                        }
                        else
                            CheckNotNull(instance);
                        args =
                        [
                            "ptr %ctx",
                            "ptr " + instance,
                            .. intrinsic
                                .Arguments.Skip(1)
                                .Zip(values.Skip(1), (type, value) => type.Llvm + " " + value),
                        ];
                        if (intrinsic.Runtime == "ha_enum_object_string")
                            args.Add("ptr null");
                    }
                }
                // The array copy forms are rewritten to one argument list: (source, source index, destination,
                // destination index, length). arraycopy3 has (source, destination, length): both indices are 0.
                if (intrinsic.Special == "arraycopy3")
                    args = ["ptr %ctx", "ptr " + values[0], "i32 0", "ptr " + values[1], "i32 0", "i32 " + values[2]];
                // ToString of an enum on a byref receiver: the value is passed as i64 (zero-extended when it is
                // 32 bits wide) with an optional second argument.
                if (intrinsic.Special == "enum_string")
                {
                    var type = intrinsic.Arguments[0].Element!;
                    string value = Fresh();
                    Line($"{value} = load {type.Llvm}, ptr {RefAddress(values[0])}, align 4");
                    if (type.Bits != 64)
                    {
                        string wide = Fresh();
                        Line($"{wide} = zext i32 {value} to i64");
                        value = wide;
                    }
                    args = ["ptr %ctx", "i64 " + value, "ptr " + (values.Length > 1 ? values[1] : "null")];
                }
                if (intrinsic.Special == "enum_object_string" && values.Length == 1)
                    args.Add("ptr null");
                // arraycopy5 passes its five arguments through; arraycopyto has (source, destination, destination
                // index) and copies the whole source, whose length is read here, from source index 0.
                if (intrinsic.Special == "arraycopy5")
                    args =
                    [
                        "ptr %ctx",
                        "ptr " + values[0],
                        "i32 " + values[1],
                        "ptr " + values[2],
                        "i32 " + values[3],
                        "i32 " + values[4],
                    ];
                if (intrinsic.Special == "arraycopyto")
                {
                    string length = ReadLength(values[0], false);
                    args =
                    [
                        "ptr %ctx",
                        "ptr " + values[0],
                        "i32 0",
                        "ptr " + values[1],
                        "i32 " + values[2],
                        "i32 " + length,
                    ];
                }
                if (intrinsic.Special == "object")
                    args.Add("ptr @ha_base_object_info");
                // Built-in exception constructors. A Special ending in "_init" has a receiver as its first value
                // (ha_exception_init fills an existing object); the receiver is taken out of `values` and put
                // back after the context. The other forms create the object (ha_exception_create).
                // The argument list is (ctx, [receiver,] exception kind, message, inner exception, parameter
                // name, use-default-message flag).
                bool exceptionInit = intrinsic.Special.EndsWith("_init");
                string? exceptionReceiver = null;
                if (exceptionInit)
                {
                    exceptionReceiver = values[0];
                    values = values.Skip(1).ToArray();
                }
                if (intrinsic.Special is "exception_new" or "exception_new_init")
                {
                    args =
                    [
                        "ptr %ctx",
                        "i32 " + intrinsic.ExceptionKind,
                        "ptr " + (values.Length > 0 ? values[0] : "null"),
                        "ptr " + (values.Length > 1 ? values[1] : "null"),
                        "ptr null",
                        "i32 " + (values.Length == 0 ? 1 : 0),
                    ];
                }
                // Argument exceptions, which carry a parameter name. For kind 6 (ArgumentException) the IL order
                // is (message, parameter name); for the other kinds it is (parameter name, message).
                if (intrinsic.Special is "exception_param" or "exception_param_init")
                {
                    string parameter = intrinsic.ExceptionKind == 6 ? values[1] : values[0];
                    string message =
                        intrinsic.ExceptionKind == 6 ? values[0]
                        : values.Length > 1 ? values[1]
                        : "null";
                    args =
                    [
                        "ptr %ctx",
                        "i32 " + intrinsic.ExceptionKind,
                        "ptr " + message,
                        "ptr " + (values.Length > 2 ? values[2] : "null"),
                        "ptr " + parameter,
                        "i32 " + (values.Length == 1 || intrinsic.ExceptionKind == 6 ? 1 : 0),
                    ];
                }
                if (exceptionInit)
                    args.Insert(1, "ptr " + exceptionReceiver);
                // Array initialization from a data blob: the second argument is the blob constant (the value
                // Pop returned for the data handle) and the byte length of the blob is appended.
                if (intrinsic.Special == "initialize")
                {
                    args[2] = "ptr " + values[1];
                    args.Add("i32 " + blobs[dataHandle!.Token].Bytes.Length);
                }
                // Substring(start): the count, length - start, is appended. tochars0, the form without a range:
                // start 0 and the whole length are appended.
                if (intrinsic.Special == "substring1")
                {
                    string length = ReadLength(values[0], false),
                        count = Fresh();
                    Line($"{count} = sub i32 {length}, {values[1]}");
                    args.Add("i32 " + count);
                }
                if (intrinsic.Special == "tochars0")
                {
                    string length = ReadLength(values[0], false);
                    args.Add("i32 0");
                    args.Add("i32 " + length);
                }
                // Produce the result. First the intrinsic families emitted by other files (native integers,
                // numerics, the collector); each returns null when the intrinsic is not one of its own. Then the
                // cases emitted inline here, and last the default: a call of intrinsic.Runtime with `args`.
                string result;
                if (
                    EmitNativeIntegerIntrinsic(
                        intrinsic,
                        values,
                        Line,
                        Fresh,
                        RefAddress,
                        label => output.AppendLine(label + ":"),
                        kind => flow!.Failure(instruction.Offset, kind)
                    ) is
                    { } nativeResult
                )
                    result = nativeResult;
                else if (
                    EmitNumericIntrinsic(
                        intrinsic,
                        values,
                        Line,
                        Fresh,
                        label => output.AppendLine(label + ":"),
                        kind => flow!.Failure(instruction.Offset, kind)
                    ) is
                    { } numericResult
                )
                    result = numericResult;
                else if (
                    EmitGcIntrinsic(
                        intrinsic,
                        Line,
                        Fresh,
                        label => output.AppendLine(label + ":"),
                        kind => flow!.Failure(instruction.Offset, kind)
                    ) is
                    { } gcResult
                )
                    result = gcResult;
                // array_convert: a numeric widening of one value from the source to the result type: float to
                // double, integer to floating point, or integer extension, unsigned when the source type is.
                else if (intrinsic.Special == "array_convert")
                {
                    var fromType = intrinsic.Arguments[0];
                    var target = intrinsic.Result;
                    result = values[0];
                    if (fromType.Llvm != target.Llvm)
                    {
                        result = Fresh();
                        string operation =
                            fromType.IsFloat ? "fpext"
                            : target.IsFloat ? (UnsignedArrayNumber(fromType) ? "uitofp" : "sitofp")
                            : UnsignedArrayNumber(fromType) ? "zext"
                            : "sext";
                        Line($"{result} = {operation} {fromType.Llvm} {values[0]} to {target.Llvm}");
                    }
                }
                // nullable_compare: a three-way comparison of two values of one primitive type, giving -1, 0
                // or 1. For floats a NaN orders below a number, and two NaN compare as 0.
                else if (intrinsic.Special == "nullable_compare")
                {
                    var type = intrinsic.Arguments[0];
                    string less = Fresh(),
                        greater = Fresh();
                    bool unsigned =
                        type.Kind
                        is TypeKind.NativeUInt
                            or TypeKind.UInt64
                            or TypeKind.UInt32
                            or TypeKind.UInt16
                            or TypeKind.Byte
                            or TypeKind.Char
                            or TypeKind.Boolean;
                    Line(
                        $"{less} = {(type.IsFloat ? "fcmp olt" : unsigned ? "icmp ult" : "icmp slt")} {type.Llvm} {values[0]}, {values[1]}"
                    );
                    Line(
                        $"{greater} = {(type.IsFloat ? "fcmp ogt" : unsigned ? "icmp ugt" : "icmp sgt")} {type.Llvm} {values[0]}, {values[1]}"
                    );
                    if (type.IsFloat)
                    {
                        string aNan = Fresh(),
                            bNan = Fresh(),
                            aOnly = Fresh(),
                            bOnly = Fresh(),
                            notA = Fresh(),
                            notB = Fresh(),
                            nanLess = Fresh(),
                            nanGreater = Fresh();
                        Line($"{aNan} = fcmp uno {type.Llvm} {values[0]}, {values[0]}");
                        Line($"{bNan} = fcmp uno {type.Llvm} {values[1]}, {values[1]}");
                        Line($"{notA} = xor i1 {aNan}, true");
                        Line($"{notB} = xor i1 {bNan}, true");
                        Line($"{aOnly} = and i1 {aNan}, {notB}");
                        Line($"{bOnly} = and i1 {bNan}, {notA}");
                        Line($"{nanLess} = or i1 {less}, {aOnly}");
                        Line($"{nanGreater} = or i1 {greater}, {bOnly}");
                        less = nanLess;
                        greater = nanGreater;
                    }
                    string positive = Fresh();
                    result = Fresh();
                    Line($"{positive} = select i1 {greater}, i32 1, i32 0");
                    Line($"{result} = select i1 {less}, i32 -1, i32 {positive}");
                }
                // Type metadata conversions without a runtime call: identity returns the argument; wrap puts a
                // pointer into field 0 of the result struct; unwrap takes field 0 out of the argument struct.
                else if (intrinsic.Special == "type_metadata_identity")
                    result = values[0];
                else if (intrinsic.Special == "type_metadata_wrap")
                {
                    result = Fresh();
                    Line($"{result} = insertvalue {intrinsic.Result.Llvm} zeroinitializer,ptr {values[0]},0");
                }
                else if (intrinsic.Special == "type_metadata_unwrap")
                {
                    result = Fresh();
                    Line($"{result} = extractvalue {intrinsic.Arguments[0].Llvm} {values[0]},0");
                }
                // Enum conversions. enum_from_bits: an i64 to the underlying type of the enum (truncated, and
                // for 8- and 16-bit types extended back to the i32 stack form). enum_bits: the enum value as
                // i64. enum_constant: a constant the intrinsic carries in its ExceptionKind field.
                else if (intrinsic.Special == "enum_from_bits")
                {
                    result = values[0];
                    int width =
                        intrinsic.Result.Kind is TypeKind.Byte or TypeKind.SByte ? 8
                        : intrinsic.Result.Kind is TypeKind.Int16 or TypeKind.UInt16 ? 16
                        : intrinsic.Result.Bits;
                    if (width < 32)
                    {
                        string narrow = Fresh();
                        Line($"{narrow} = trunc i64 {values[0]} to i{width}");
                        result = Fresh();
                        Line(
                            $"{result} = {(intrinsic.Result.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} i{width} {narrow} to i32"
                        );
                    }
                    else if (width == 32)
                    {
                        result = Fresh();
                        Line($"{result} = trunc i64 {values[0]} to i32");
                    }
                }
                else if (intrinsic.Special == "enum_bits")
                {
                    result = values[0];
                    if (intrinsic.Arguments[0].Bits != 64)
                    {
                        result = Fresh();
                        Line($"{result} = zext i32 {values[0]} to i64");
                    }
                }
                else if (intrinsic.Special == "enum_constant")
                    result = intrinsic.ExceptionKind.ToString(System.Globalization.CultureInfo.InvariantCulture);
                // A type test whose answer was decided at compile time.
                else if (intrinsic.Special is "type_implements_true" or "type_implements_false")
                    result = intrinsic.Special == "type_implements_true" ? "1" : "0";
                // ref_cas: compare-and-exchange of an object reference (location, value, comparand), emitted as
                // a plain load, compare, select and store rather than an atomic instruction. Returns the
                // previous value.
                else if (intrinsic.Special == "ref_cas")
                {
                    string address = RefAddress(values[0]),
                        equal = Fresh(),
                        replacement = Fresh();
                    CheckNotNull(address);
                    result = Fresh();
                    Line($"{result} = load ptr, ptr {address}, align {pointerAlign}");
                    Line($"{equal} = icmp eq ptr {result}, {values[2]}");
                    Line($"{replacement} = select i1 {equal}, ptr {values[1]}, ptr {result}");
                    Line($"store ptr {replacement}, ptr {address}, align {pointerAlign}");
                }
                // Length of an array or string and the string indexer are read inline instead of calling the
                // runtime function named in the intrinsic. The receiver was null-checked above; the indexer is
                // bounds-checked and the UTF-16 code unit is zero-extended to i32.
                else if (intrinsic.Runtime == "ha_sequence_length")
                    result = ReadLength(values[0], false);
                else if (intrinsic.Runtime == "ha_string_char")
                {
                    string address = ElementAddress(values[0], values[1], "i16", false),
                        unit = Fresh();
                    result = Fresh();
                    Line($"{unit} = load i16, ptr {address}, align 2");
                    Line($"{result} = zext i16 {unit} to i32");
                }
                // The default: call the runtime function. "initialize" is void in IL, but its runtime function
                // returns an i32 status, which is checked below.
                else
                {
                    result = Fresh();
                    Line(
                        $"{(intrinsic.Result == CliType.Void && intrinsic.Special != "initialize" ? "" : result + " = ")}call {(intrinsic.Special == "initialize" ? "i32" : intrinsic.Result.Llvm)} @{intrinsic.Runtime}({string.Join(", ", args)})"
                    );
                }
                // After the call: route a pending exception, then release the roots taken for the call.
                CheckPending();
                foreach (int root in constrainedRoots)
                    Line($"store ptr null, ptr %callroot{root}");
                if (intrinsic.Special == "constrained_box")
                    Line("store ptr null, ptr %newroot");
                // Checks on the result, by its meaning:
                //   - "initialize": a non-zero status raises kind 12 (InvalidOperationException).
                //   - a reference result: null means the runtime failed without raising, so the exception is
                //     derived from the runtime status (operation 2 for ha_string_* functions); skipped for
                //     intrinsics that may legitimately return null.
                //   - any other non-void result, except for the intrinsics in the exclusion list: a negative value
                //     raises kind 12.
                if (intrinsic.Special == "initialize")
                {
                    string ok = Fresh(),
                        label = "initialized" + temp++;
                    Line($"{ok} = icmp eq i32 {result}, 0");
                    Line($"br i1 {ok}, label %{label}, label %{flow!.Failure(instruction.Offset, 12)}");
                    output.AppendLine(label + ":");
                }
                else if (intrinsic.Result.IsReference)
                {
                    if (!intrinsic.NullableResult)
                        CheckNotNull(result, 0, intrinsic.Runtime.StartsWith("ha_string_") ? 2 : 0);
                }
                else if (
                    intrinsic.Result != CliType.Void
                    && intrinsic.Special != "callback_invoke"
                    && intrinsic.Special != "string_algorithm"
                    && intrinsic.Special != "object_equality"
                    && !intrinsic.Special.StartsWith("native_")
                    && !intrinsic.Special.StartsWith("gc_")
                    && !intrinsic.Special.StartsWith("numeric_")
                    && !intrinsic.Special.StartsWith("enum_")
                    && !intrinsic.Special.StartsWith("nullable_")
                    && !intrinsic.Special.StartsWith("type_metadata_")
                    && intrinsic.Special != "array_convert"
                    && intrinsic.Special != "array_shape"
                    && !intrinsic.Special.StartsWith("constrained_")
                    && !intrinsic.Runtime.StartsWith("ha_math_")
                    && intrinsic.Runtime is not ("ha_sequence_length" or "ha_string_char")
                )
                    CheckNonnegative(result);
                // "invert": the IL method returns the logical negation of what the runtime function returns.
                if (intrinsic.Special == "invert")
                {
                    string inverted = Fresh();
                    Line($"{inverted} = xor i32 {result}, 1");
                    result = inverted;
                }
                // The ABI string helper creates a fresh char array with a
                // private native descriptor. Publish its canonical AOT identity
                // before exposing it to casts, covariance or Array.Copy.
                if (intrinsic.Runtime == "ha_string_to_array")
                    Line($"store ptr {TypeInfo(intrinsic.Result)}, ptr {result}, align {pointerAlign}");
                if (intrinsic.Result != CliType.Void)
                    Push(intrinsic.Result, result);
            }
            // newobj with a constructor compiled from IL.
            else if (opcode == "newobj")
            {
                var ctor = Target(instruction);
                // A value type: the constructor's `this` is a byref. Zero the temporary of this instruction,
                // call the constructor on its address (no owner: it is in the frame) with the remaining
                // arguments popped last to first, and push the resulting struct value.
                if (ctor.Arguments[0].IsByRef)
                {
                    var valueType = ctor.Arguments[0].Element!;
                    string address = "%newstruct" + instruction.Offset;
                    Line($"store {valueType.Llvm} zeroinitializer, ptr {address}");
                    var args = new string[ctor.Arguments.Length];
                    args[0] = ByRef(address, "null");
                    for (int j = args.Length - 1; j > 0; --j)
                        args[j] = Pop().Value;
                    Call(ctor, args);
                    string loaded = Fresh();
                    Line($"{loaded} = load {valueType.Llvm}, ptr {address}");
                    Push(valueType, loaded);
                    Line($"br label %il{instruction.Next}");
                    continue;
                }
                // A class: allocate from the type descriptor, then run the constructor on the new object.
                var layout = Layout(ctor.Arguments[0]);
                string instance = Fresh();
                // Arguments remain rooted across allocation; the new object is rooted
                // separately before consuming arguments and invoking its constructor.
                Line($"{instance} = call ptr @ha_alloc(ptr %ctx, ptr @{layout.Symbol}_info)");
                CheckNotNull(instance, 0);
                Store("newroot", ctor.Arguments[0], instance);
                // An exception object gets the message text of its type (a UTF-16 constant of the module, pointer
                // and length) recorded in it before the constructor runs.
                if (Accepts(CliType.Exception, ctor.Arguments[0]))
                {
                    string message = ExceptionTypeMessage(ctor.Arguments[0]);
                    Line(
                        $"call void @ha_exception_set_type_message(ptr {instance}, ptr @{literals[message]}, i32 {message.Length})"
                    );
                }
                var values = new string[ctor.Arguments.Length];
                values[0] = instance;
                for (int j = values.Length - 1; j > 0; --j)
                    values[j] = Pop().Value;
                Call(ctor, values);
                // The object is now rooted by its evaluation-stack slot, so %newroot is released.
                Push(ctor.Arguments[0], instance);
                Store("newroot", ctor.Arguments[0], "null");
            }
            // call, callvirt of a method compiled from IL or of a native method.
            else if (opcode is "call" or "callvirt")
            {
                // The call of System.Object's constructor from a derived constructor does nothing: only the
                // receiver is removed from the stack.
                if (IsObjectConstructor(instruction))
                    Pop();
                else
                {
                    var target = Target(instruction);
                    var values = new string[target.Arguments.Length];
                    for (int j = values.Length - 1; j >= 0; --j)
                        values[j] = Pop().Value;
                    // A constrained. call whose constraint type is a reference type: the receiver on the stack
                    // is a byref to the reference, so load the reference and call on it.
                    if (ConstrainedReceiver(methodModel, instruction) is { IsReference: true })
                    {
                        string address = RefAddress(values[0]),
                            receiver = Fresh();
                        Line($"{receiver} = load ptr,ptr {address},align {pointerAlign}");
                        values[0] = receiver;
                    }
                    // callvirt throws NullReferenceException on a null receiver, also for non-virtual methods.
                    if (opcode == "callvirt")
                        CheckNotNull(target.Arguments[0].IsByRef ? RefAddress(values[0]) : values[0]);
                    string result = Call(target, values);
                    if (target.Signature.ReturnType != CliType.Void)
                        Push(target.Signature.ReturnType, result);
                }
            }
            // box. Three cases by the type of the token: Nullable<T> (the helper @ha_nullable_box_<type symbol>
            // returns the result, typed as a box of T), a reference type (no operation), any other value type
            // (allocate the box of the type and copy the value into its payload, field 1 after the object header).
            else if (opcode == "box")
            {
                var type = TokenType(instruction);
                if (NullableElement(type) is { } nullableElement)
                {
                    // The helper allocates. Keep the operand in its registered
                    // evaluation-stack slot until the box exists, then pop it.
                    int operandIndex = stack.Count - 1;
                    var operand = stack[operandIndex];
                    string kept = Load($"aggregate{operandIndex}_{operand.Symbol}", operand),
                        result = Fresh();
                    Line($"{result} = call ptr @ha_nullable_box_{type.Symbol}(ptr %ctx, {type.Llvm} {kept})");
                    CheckPending();
                    Pop();
                    Push(new(TypeKind.Boxed, Element: nullableElement), result);
                }
                else if (type.IsReference)
                {
                    var value = Pop();
                    Push(type, value.Value);
                }
                else
                {
                    string instance = Fresh(),
                        address = Fresh();
                    Line($"{instance} = call ptr @ha_alloc(ptr %ctx, ptr @{BoxSymbol(type)}_info)");
                    CheckNotNull(instance, 0);
                    var value = Pop();
                    Line($"{address} = getelementptr %{BoxSymbol(type)}, ptr {instance}, i32 0, i32 1");
                    Line($"store {type.Llvm} {value.Value}, ptr {address}, align {pointerAlign}");
                    Push(new(TypeKind.Boxed, Element: type), instance);
                }
            }
            // unbox, unbox.any to a value type. unbox yields a byref into the box, owned by the box; unbox.any
            // yields the value. The unbox function checks the object against the type descriptor and returns the
            // address of the payload, or leaves an exception pending.
            else if ((opcode is "unbox" or "unbox.any") && !TokenType(instruction).IsReference)
            {
                var instance = Pop();
                var type = TokenType(instruction);
                string address = Fresh();
                // Nullable<T>: the helper generated for the nullable type returns the Nullable<T> value itself
                // (`address` then names a value, not an address).
                if (NullableElement(type) != null)
                {
                    if (opcode == "unbox")
                        throw new CompilationException(
                            "Managed references into nullable boxes are unsupported; use unbox.any"
                        );
                    Line(
                        $"{address} = call {type.Llvm} @ha_nullable_unbox_{type.Symbol}(ptr %ctx, ptr {instance.Value})"
                    );
                    CheckPending();
                    Push(type, address);
                }
                else
                {
                    Line(
                        $"{address} = call ptr @{UnboxFunction(type)}(ptr %ctx, ptr {instance.Value}, ptr {TypeInfo(type)})"
                    );
                    CheckPending();
                    if (opcode == "unbox")
                        Push(new(TypeKind.ByRef, Element: type), ByRef(address, instance.Value));
                    else
                    {
                        string value = Fresh();
                        Line($"{value} = load {type.Llvm}, ptr {address}, align {pointerAlign}");
                        Push(type, value);
                    }
                }
            }
            // isinst, castclass, and unbox.any to a reference type (which is a cast). `ok` is whether the
            // object is an instance of the type: for System.Object any non-null object; for a type tested
            // through a generated interface test function, the result of that function; otherwise ha_object_is,
            // which follows the base type chain of the object's descriptor.
            else if (opcode is "isinst" or "castclass" or "unbox.any")
            {
                var value = Pop();
                var type = TokenType(instruction);
                string match = Fresh(),
                    ok = Fresh();
                if (type == CliType.Object)
                {
                    Line($"{ok} = icmp ne ptr {value.Value}, null");
                }
                else
                {
                    if (InterfaceTest(type))
                    {
                        interfaceTests.Add(type);
                        Line($"{match} = call i32 @{InterfaceTestSymbol(type)}(ptr {value.Value})");
                    }
                    else
                        Line(
                            $"{match} = call i32 @ha_object_is(ptr {value.Value}, ptr {TypeInfo(NullableElement(type) ?? type)})"
                        );
                    Line($"{ok} = icmp ne i32 {match}, 0");
                }
                // isinst gives the object or null. A cast lets null through and otherwise raises kind 17
                // (InvalidCastException). When the token is a value type, the result is typed as its box.
                if (opcode == "isinst")
                {
                    string result = Fresh();
                    Line($"{result} = select i1 {ok}, ptr {value.Value}, ptr null");
                    Push(type.IsReference ? type : new(TypeKind.Boxed, Element: type), result);
                }
                else
                {
                    string isNull = Fresh(),
                        valid = Fresh(),
                        label = "cast_ok" + temp++;
                    Line($"{isNull} = icmp eq ptr {value.Value}, null");
                    Line($"{valid} = or i1 {ok}, {isNull}");
                    Line($"br i1 {valid}, label %{label}, label %{flow!.Failure(instruction.Offset, 17)}");
                    output.AppendLine(label + ":");
                    Push(type.IsReference ? type : new(TypeKind.Boxed, Element: type), value.Value);
                }
            }
            // endfilter (only in an outlined filter function): release the root frame and return the filter's
            // decision to the runtime.
            else if (opcode == "endfilter")
            {
                var value = Pop();
                Line("call i32 @ha_roots_pop(ptr %ctx, ptr %rootframe)");
                Line($"ret i32 {value.Value}");
                terminated = true;
            }
            // throw, rethrow: make the exception pending and take the exception route of this instruction.
            // rethrow reads the exception from the slot of the catch handler that contains the instruction;
            // with stack traces on it uses ha_exception_restore instead of ha_exception_throw.
            else if (opcode is "throw" or "rethrow")
            {
                string exception;
                if (opcode == "throw")
                    exception = Pop().Value;
                else
                {
                    exception = Fresh();
                    Line($"{exception} = load ptr, ptr %ehslot{exceptionModel.CatchAt(instruction.Offset)!.Id}");
                }
                Line(
                    $"call void @{(stackTraceEnabled && opcode == "rethrow" ? "ha_exception_restore" : "ha_exception_throw")}(ptr %ctx, ptr {exception})"
                );
                Line($"br label %{flow!.Exceptional(instruction.Offset)}");
                terminated = true;
            }
            // leave: branch to a route that runs the finally blocks between this instruction and the
            // destination and then continues at the destination.
            else if (opcode is "leave" or "leave.s")
            {
                Line($"br label %{flow!.Leave(instruction.Offset, instruction.Operand)}");
                terminated = true;
            }
            // endfinally: resume whatever entered the finally block (a leave or an exception in flight); the
            // continuation was recorded on entry.
            else if (opcode == "endfinally")
            {
                flow!.EndFinally(instruction.Offset);
                terminated = true;
            }
            // ret: unlink the root frame, if this function registered one, and return.
            else if (opcode == "ret")
            {
                string value = methodModel.Signature.ReturnType == CliType.Void ? "" : Pop().Value;
                if (registerRoots)
                    Line("call i32 @ha_roots_pop(ptr %ctx, ptr %rootframe)");
                Line(
                    methodModel.Signature.ReturnType == CliType.Void
                        ? "ret void"
                        : $"ret {methodModel.Signature.ReturnType.Llvm} {value}"
                );
                terminated = true;
            }
            // br, br.s: an unconditional branch to the block of the target offset.
            else if (instruction.Op.FlowControl == System.Reflection.Emit.FlowControl.Branch)
            {
                Line($"br label %il{instruction.Operand}");
                terminated = true;
            }
            // switch: a jump table indexed from 0; an index outside the table falls through to the next
            // instruction, which is the default of the LLVM switch.
            else if (opcode == "switch")
            {
                var index = Pop();
                output.AppendLine($"  switch i32 {index.Value}, label %il{instruction.Next} [");
                for (int i = 0; i < instruction.Targets!.Length; i++)
                    output.AppendLine($"    i32 {i}, label %il{instruction.Targets[i]}");
                output.AppendLine("  ]");
                terminated = true;
            }
            // Conditional branches: compare, then branch to the target or to the next instruction.
            else if (instruction.Op.FlowControl == System.Reflection.Emit.FlowControl.Cond_Branch)
            {
                // predicate: the LLVM integer comparison; type: the LLVM type of the operands.
                string predicate,
                    left,
                    right,
                    type;
                // brtrue, brfalse: one operand compared with zero, or with null for a reference.
                if (opcode.StartsWith("brtrue") || opcode.StartsWith("brfalse"))
                {
                    var operand = Pop();
                    left = operand.Value;
                    right = operand.Type.IsReference ? "null" : "0";
                    type = operand.Type.Llvm;
                    predicate = opcode.StartsWith("brtrue") ? "ne" : "eq";
                }
                // beq, bne.un, bge, bgt, ble, blt and their .un forms: two operands. The ".un" forms compare
                // integers as unsigned; the remaining name, blt.un, is the default arm.
                else
                {
                    var rightOperand = Pop();
                    var leftOperand = Pop();
                    right = rightOperand.Value;
                    left = leftOperand.Value;
                    type = leftOperand.Type.Llvm;
                    // The opcode name without the short-form suffix ".s".
                    string basis = opcode.EndsWith(".s") ? opcode[..^2] : opcode;
                    predicate = basis switch
                    {
                        "beq" => "eq",
                        "bne.un" => "ne",
                        "bge" => "sge",
                        "bge.un" => "uge",
                        "bgt" => "sgt",
                        "bgt.un" => "ugt",
                        "ble" => "sle",
                        "ble.un" => "ule",
                        "blt" => "slt",
                        _ => "ult",
                    };
                }
                // Floating-point operands use fcmp, with the predicate that FloatPredicate maps the integer one
                // to.
                string condition = Fresh();
                Line(
                    $"{condition} = {(type is "float" or "double" ? "fcmp " + FloatPredicate(predicate) : "icmp " + predicate)} {type} {left}, {right}"
                );
                Line($"br i1 {condition}, label %il{instruction.Operand}, label %il{instruction.Next}");
                terminated = true;
            }
            // Every LLVM block needs a terminator: fall through to the block of the next IL instruction.
            if (!terminated)
                Line($"br label %il{instruction.Next}");
        }
        // After the instructions: the deferred blocks of ExceptionLowering (exception routes, failure blocks,
        // leave routes, finally continuations) and the `fault` block that traps on a failed registration or an
        // impossible continuation.
        if (objects)
        {
            flow!.Finish();
            output.AppendLine("fault:\n  call void @llvm.trap()\n  unreachable");
        }
        output.AppendLine("}\n");
        // Emits the debugger declaration of an argument or local. slot is the storage name without "%", name
        // the source name, argument the 1-based parameter position (0 for a local or inside a filter function),
        // rootIndex the index of the variable in %roots.
        void Declare(string slot, string name, CliType type, int argument, int rootIndex)
        {
            // A local is scoped to the lexical block that declares it, when the PDB gave one; arguments and
            // other locals are scoped to the whole function.
            int variableScope =
                slot.StartsWith("l") && int.TryParse(slot[1..], out int localIndex)
                    ? localDebugScopes.GetValueOrDefault(localIndex, subprogram)
                    : subprogram;
            int variable = AddDebug(
                $"!DILocalVariable(name: \"{Escape(name)}\", {(argument > 0 ? $"arg: {argument}, " : "")}scope: !{variableScope}, file: !{file}, line: {firstLine}, type: {DebugType(type)})"
            );
            // O0 backends do not consistently retain dbg.declare on a GEP temporary.
            // Describe the root-frame alloca plus a constant offset directly.
            string address = objects && type.IsReference && outlinedFilter == null ? "%roots" : "%" + slot;
            string expression = address == "%roots" ? $"DW_OP_plus_uconst, {rootIndex * (pointerBits / 8)}" : "";
            int declarationLoc = AddDebug($"!DILocation(line: {firstLine}, column: 1, scope: !{variableScope})");
            output.AppendLine(
                $"  call void @llvm.dbg.declare(metadata ptr {address}, metadata !{variable}, metadata !DIExpression({expression})), !dbg !{declarationLoc}"
            );
        }
    }

    /// <summary>
    /// Returns the index of the !DIFile debug node of a source file, creating the node the first time the path
    /// is seen.
    /// </summary>
    /// <param name="path">The path of the source file, or of the assembly when there is no PDB.</param>
    private int FileDebug(string path)
    {
        if (files.TryGetValue(path, out int fileIndex))
            return fileIndex;
        fileIndex = AddDebug(
            $"!DIFile(filename: \"{Escape(Path.GetFileName(path))}\", directory: \"{Escape(Path.GetDirectoryName(path) ?? "")}\")"
        );
        files.Add(path, fileIndex);
        return fileIndex;
    }

    /// <summary>
    /// Appends a debug metadata node to the module and returns its index. The node is referred to as
    /// <c>!&lt;index&gt;</c> in the emitted text.
    /// </summary>
    /// <param name="value">The node text, without the leading <c>!N = </c>.</param>
    private int AddDebug(string value)
    {
        debug.Add(value);
        return debug.Count - 1;
    }

    /// <summary>
    /// Escapes a string for use inside a quoted LLVM metadata string: backslash, double quote, line feed and
    /// carriage return are written as a backslash followed by the two hexadecimal digits of the character.
    /// </summary>
    private static string Escape(string value) =>
        value.Replace("\\", "\\5C").Replace("\"", "\\22").Replace("\n", "\\0A").Replace("\r", "\\0D");
}
