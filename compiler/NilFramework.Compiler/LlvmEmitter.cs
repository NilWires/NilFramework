using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private void EmitRuntimeDeclarations(StringBuilder output)
    {
        if(memberwiseClone)output.AppendLine("declare ptr @hex_object_clone(ptr,ptr)");
        if(weakReferencesEnabled)output.AppendLine("declare void @hex_weak_bind(ptr,ptr,ptr)\ndeclare ptr @hex_weak_read(ptr,ptr)");
        if(stackTraceEnabled)output.AppendLine("%hex_trace_frame = type { ptr, i32, i32, ptr, i32, i32 }\n@hex_trace_frame_type = external constant %ha_type_info\ndeclare ptr @hex_stack_trace(ptr,ptr)");
        output.AppendLine("declare i32 @ha_collect(ptr)\ndeclare i32 @ha_heap_stats(ptr,ptr)");
        output.AppendLine("declare void @ha_delegate_visit(ptr,ptr,ptr,ptr,ptr,ptr)");
        output.AppendLine("declare i32 @ha_callback_unregister(ptr,i32)\ndeclare i32 @ha_callback_is_registered(ptr,i32)\ndeclare ptr @ha_callback_take_exception(ptr,i32)");
        output.AppendLine("%ha_eh_frame = type { ptr, ptr, ptr, ptr, i32 }\n%ha_eh_state = type { ptr, ptr, i32, i32 }\n%ha_eh_boundary = type { ptr }\ndeclare i32 @ha_eh_push(ptr, ptr, ptr, ptr, ptr)\ndeclare void @ha_eh_search(ptr)\ndeclare i32 @ha_eh_selected(ptr, ptr)\ndeclare i32 @ha_filter_invoke(ptr, ptr, ptr)\ndeclare ptr @ha_eh_suspend(ptr, ptr)\ndeclare void @ha_eh_resume(ptr, ptr)\ndeclare void @ha_eh_boundary_enter(ptr, ptr)\ndeclare void @ha_eh_boundary_leave(ptr, ptr)");
        output.AppendLine("%ha_value_root = type { ptr, ptr, ptr, ptr }\ndeclare i32 @ha_value_root_push(ptr, ptr, ptr, ptr, ptr)");
        output.AppendLine($"%ha_root_frame = type {{ ptr, ptr, {SizeType}, ptr }}");
        output.AppendLine("@ha_delegate_base_type = external constant %ha_type_info\n@ha_action_type = external constant %ha_type_info\n@ha_pin_callback_type = external constant %ha_type_info\ndeclare ptr @ha_delegate_new(ptr, ptr, ptr, ptr, i32, i32)\ndeclare void @ha_delegate_invoke0(ptr, ptr)\ndeclare void @ha_delegate_invoke1(ptr, ptr, ptr)\ndeclare void @ha_delegate_invoke2(ptr, ptr, ptr, ptr)\ndeclare ptr @ha_delegate_combine(ptr, ptr, ptr)\ndeclare ptr @ha_delegate_remove(ptr, ptr, ptr)\ndeclare i32 @ha_delegate_equal(ptr, ptr, ptr)");
        output.AppendLine("%ha_exception = type { ptr, ptr, ptr, ptr, i32, ptr, i32 }");
        output.AppendLine("%ha_type_info = type { i32, i32, i32, ptr, i32, i32, ptr }");
        output.AppendLine($"@ha_base_object_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 {pointerBits / 8}, i32 0, ptr null, i32 0, i32 0, ptr null }}");
        output.AppendLine("@ha_numeric_abi_1 = external constant i32\n@ha_runtime_abi_5 = external constant i32");
        output.AppendLine($"@ha_runtime_abi_5_ptr{pointerBits} = external constant i32");
        output.AppendLine($"declare i32 @ha_roots_push(ptr, ptr, ptr, {SizeType})\ndeclare i32 @ha_roots_pop(ptr, ptr)\ndeclare ptr @ha_alloc(ptr, ptr)\ndeclare void @llvm.trap()");
        if(optimizeManaged) output.AppendLine("declare void @llvm.assume(i1)");
        output.AppendLine("@ha_string_type = external constant %ha_type_info");
        output.AppendLine("@ha_exception_types = external constant [19 x %ha_type_info]\ndeclare i32 @ha_object_is(ptr, ptr)\ndeclare i32 @ha_exception_matches_type(ptr, ptr)");
        // ABI-5 pending() reads only its HaContext; it cannot collect, mutate or
        // call managed code. Unknown native calls still invalidate this read.
        // The type of an object is the first word of its header. Optimized code compares it in place; the copy in
        // the runtime stays the definition that is linked.
        output.AppendLine(optimizeManaged
            ? $"define available_externally i32 @ha_object_type_equals(ptr %object, ptr %type) alwaysinline nounwind {{\nentry:\n  %missing = icmp eq ptr %object, null\n  br i1 %missing, label %no, label %compare\ncompare:\n  %actual = load ptr, ptr %object, align {pointerBits/8}\n  %same = icmp eq ptr %actual, %type\n  %result = zext i1 %same to i32\n  ret i32 %result\nno:\n  ret i32 0\n}}"
            : "declare i32 @ha_object_type_equals(ptr, ptr)");
        output.AppendLine("declare ptr @ha_exception_pending(ptr)"+(optimizeManaged ? " nounwind willreturn memory(argmem: read)" : ""));
        output.AppendLine("declare ptr @ha_exception_take(ptr)\ndeclare void @ha_exception_restore(ptr, ptr)\ndeclare void @ha_exception_raise(ptr, i32)\ndeclare void @ha_exception_raise_status(ptr, i32)\ndeclare void @ha_exception_throw(ptr, ptr)\ndeclare void @ha_debug_exception(ptr, ptr, i32)\ndeclare i32 @ha_exception_matches(ptr, i32)");
        output.AppendLine("declare ptr @ha_exception_new(ptr, i32, ptr, ptr)\ndeclare ptr @ha_exception_message(ptr, ptr)\ndeclare ptr @ha_exception_inner(ptr, ptr)");
        output.AppendLine("declare void @ha_exception_set_type_message(ptr, ptr, i32)\ndeclare void @ha_exception_init(ptr, ptr, i32, ptr, ptr, ptr, i32)\ndeclare ptr @ha_exception_create(ptr, i32, ptr, ptr, ptr, i32)\ndeclare ptr @ha_exception_param(ptr, ptr)");
        foreach (string operation in new[] { "sadd", "uadd", "ssub", "usub", "smul", "umul" }) foreach(int width in new[] {32,64}) output.AppendLine($"declare {{ i{width}, i1 }} @llvm.{operation}.with.overflow.i{width}(i{width}, i{width})");
        EmitNumericDeclarations(output);
        foreach (var layout in layouts.Values.OrderBy(l => InheritanceDepth(l.Type)))
        {
            string type = "%" + layout.Symbol;
            var fields=(layout.ValueType ? Array.Empty<string>() : new[] {layout.Base is {Definition.IsNil:false} bt ? "%"+Layout(bt).Symbol : layout.Base?.Kind==TypeKind.Exception ? "%ha_exception" : "ptr"}).Concat(layout.Fields.Select(f => f.Type.Llvm)).ToList();
            if (fields.Count==0) fields.Add("i8");
            output.AppendLine($"{type} = type {{ {string.Join(", ",fields)} }}");
        }
        foreach (var layout in layouts.Values.OrderBy(l => InheritanceDepth(l.Type)))
        {
            string type = "%" + layout.Symbol;
            var offsetsList = ReferencePaths(layout).Select(path => $"i32 ptrtoint (ptr getelementptr ({type}, ptr null, i32 0, {string.Join(", ",path.Select(i => "i32 " + i))}) to i32)").ToList();
            string offsets = "null";
            if (offsetsList.Count > 0)
            {
                offsets = "@" + layout.Symbol + "_refs";
                output.AppendLine($"{offsets} = private constant [{offsetsList.Count} x i32] [{string.Join(", ",offsetsList)}]");
            }
            output.AppendLine($"@{layout.Symbol}_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 ptrtoint (ptr getelementptr ({type}, ptr null, i32 1) to i32), i32 {offsetsList.Count}, ptr {offsets}, i32 {(layout.ValueType ? 4 : 0)}, i32 0, ptr {(layout.Base == null ? "null" : TypeInfo(layout.Base))} }}");
        }
        foreach(var type in signatures.DelegateInstances.ToArray()) {
            string name=DelegateDescriptor(type);int p=pointerBits/8;
            output.AppendLine($"@{name}_refs = private constant [2 x i32] [i32 {p}, i32 {p*2}]");
            output.AppendLine($"@{name} = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 {p*4+8}, i32 2, ptr @{name}_refs, i32 0, i32 0, ptr @ha_delegate_base_type }}");
        }
        EmitBoxingGlobals(output);
        EmitSequenceGlobals(output);
    }

    private void EmitMethod(StringBuilder output, MethodModel m, VerifiedBody body, Handler? outlinedFilter = null)
    {
        var original=m;
        if (outlinedFilter!=null) {
            m=m with { Symbol=FilterSymbol(original,outlinedFilter), Name=m.Name+" [filter]", Regions=[],
                Signature=new System.Reflection.Metadata.MethodSignature<CliType>(m.Signature.Header,CliType.Int32,m.Signature.RequiredParameterCount,m.Signature.GenericParameterCount,m.Signature.ParameterTypes),
                Instructions=m.Instructions.Where(i => outlinedFilter.InFilter(i.Offset)).ToList() };
            body=new(body.Inputs.Where(p => outlinedFilter.InFilter(p.Key)).ToDictionary(p => p.Key,p => p.Value));
        }
        int firstOffset=outlinedFilter?.Region.FilterOffset ?? 0;
        var points = pdb?.GetMethodDebugInformation(m.Handle).GetSequencePoints().Where(p => !p.IsHidden).ToArray() ?? [];
        string source = assemblyPath;
        var document = points.Length > 0 ? points[0].Document : default;
        if (pdb != null && !document.IsNil) source = pdb.GetString(pdb.GetDocument(document).Name);
        int file = FileDebug(source), firstLine = points.Length > 0 ? points[0].StartLine : 1;
        var numericDebug = new Dictionary<CliType,int>();
        string DebugType(CliType t) {
            if(t==CliType.Void) return "null";
            if(t.IsReference) return "!"+referenceType;
            if(t.IsByRef) {
                // A debug slot contains the address component; its GC owner is
                // stored separately. Describing it as Int32 loses the address
                // when LLVM promotes the slot to a register.
                if(!numericDebug.TryGetValue(t,out int id)) {
                    id=AddDebug($"!DIDerivedType(tag: DW_TAG_pointer_type, baseType: {DebugType(t.Element!)}, size: {pointerBits})");
                    numericDebug.Add(t,id);
                }
                return "!"+id;
            }
            if(t.IsInteger || t.IsFloat) {
                if(!numericDebug.TryGetValue(t,out int id)) {
                    string encoding=t.IsFloat ? "DW_ATE_float" : t.Kind is TypeKind.NativeUInt or TypeKind.UInt64 or TypeKind.UInt32 or TypeKind.UInt16 or TypeKind.Byte or TypeKind.Char ? "DW_ATE_unsigned" : "DW_ATE_signed";
                    id=AddDebug($"!DIBasicType(name: \"{t.Kind}\", size: {t.Bits}, encoding: {encoding})"); numericDebug.Add(t,id);
                }
                return "!"+id;
            }
            return "!"+intType;
        }
        int types = AddDebug($"!{{{string.Join(", ", new[] { DebugType(m.Signature.ReturnType) }.Concat(m.Arguments.Select(DebugType)))}}}");
        int subType = AddDebug($"!DISubroutineType(types: !{types})");
        int subprogram = AddDebug($"distinct !DISubprogram(name: \"{Escape(m.Name)}\", linkageName: \"{m.Symbol}\", scope: !{file}, file: !{file}, line: {firstLine}, type: !{subType}, scopeLine: {firstLine}, spFlags: DISPFlagDefinition, unit: !{unit})");
        int startLoc = AddDebug($"!DILocation(line: {firstLine}, column: 1, scope: !{subprogram})");
        var lexicalScopes=new List<(int Start,int End,int Id)>();
        var localDebugScopes=new Dictionary<int,int>();
        if(pdb!=null) foreach(var scope in pdb.GetLocalScopes(m.Handle).Select(pdb.GetLocalScope).OrderBy(s => s.StartOffset).ThenByDescending(s => s.Length)) {
            int end=scope.StartOffset+scope.Length;
            int parent=lexicalScopes.Where(s => s.Start<=scope.StartOffset && s.End>=end).OrderBy(s => s.End-s.Start).Select(s => s.Id).DefaultIfEmpty(subprogram).First();
            var point=points.LastOrDefault(p => p.Offset<=scope.StartOffset); int line=point.StartLine>0 ? point.StartLine : firstLine;
            int id=AddDebug($"distinct !DILexicalBlock(scope: !{parent}, file: !{file}, line: {line}, column: 1)");
            lexicalScopes.Add((scope.StartOffset,end,id));
            foreach(var h in scope.GetLocalVariables()) localDebugScopes[pdb.GetLocalVariable(h).Index]=id;
        }
        var arguments = m.Arguments.Select((t, i) => $"{t.Llvm} %a{i}").ToList();
        // The entry point of a program with top-level statements is Main(string[] args). The startup code calls the
        // entry with the context only: there is no command line, and args is null.
        bool entryArguments = EntryTakesArguments(m);
        if (entryArguments) arguments.Clear();
        if (objects) arguments.Insert(0, "ptr %ctx");
        if (outlinedFilter!=null) arguments=["ptr %ctx","ptr %environment","ptr %filter_exception"];
        string traceName=m.Name,traceFile=points.Length>0?Path.GetFileName(source):"";
        if(stackTraceEnabled){
            output.AppendLine($"@{m.Symbol}_trace_name = private constant [{traceName.Length} x i16] [{string.Join(", ",traceName.Select(c=>"i16 "+(int)c))}]");
            output.AppendLine(traceFile.Length==0?$"@{m.Symbol}_trace_file = private constant [1 x i16] zeroinitializer":$"@{m.Symbol}_trace_file = private constant [{traceFile.Length} x i16] [{string.Join(", ",traceFile.Select(c=>"i16 "+(int)c))}]");
        }
        bool borrowed=objects && !stackTraceEnabled && outlinedFilter==null && borrowedRoots.Contains(m.Identity);
        // These functions have only verified managed call sites, which enter
        // with no pending exception. Native entry/callback boundaries keep checks.
        output.AppendLine($"define {(borrowed ? "internal " : "")}{m.Signature.ReturnType.Llvm} @{m.Symbol}({string.Join(", ", arguments)}) {InlinePolicy(m)} !dbg !{subprogram} {{\nentry:");
        if (entryArguments) output.AppendLine("  %a0 = getelementptr i8, ptr null, i32 0");
        int pointerAlign = pointerBits / 8;
        if(objects && NeedsGcStats(m))
            output.AppendLine($"  %gc_heap_stats = alloca [9 x {SizeType}], align {pointerAlign}");
        bool registerRoots=objects && (stackTraceEnabled || outlinedFilter!=null || !(borrowedRoots.Contains(m.Identity) || frameless.Contains(m.Identity)));
        int originalRoots=m.Arguments.Length + m.Locals.Length + m.MaxStack + 1 + m.Regions.Length;
        int roots = originalRoots + (objects ? m.MaxStack+1 : 0);
        int baseStack = m.Arguments.Length + m.Locals.Length;
        var exceptionModel = outlinedFilter==null ? exceptionModels[m.Identity] : new ExceptionModel(this,m);
        var flow = objects ? new ExceptionLowering(m, exceptionModel, output, roots, SizeType,registerRoots,registerRoots ? m.MaxStack+1 : 0) : null;
        if (objects)
        {
            if(stackTraceEnabled){
                output.AppendLine($"  %trace_frame = alloca %hex_trace_frame, align {pointerAlign}\n  store %hex_trace_frame {{ ptr @{m.Symbol}_trace_name, i32 {traceName.Length}, i32 0, ptr @{m.Symbol}_trace_file, i32 {traceFile.Length}, i32 0 }}, ptr %trace_frame\n  %trace_ip = getelementptr %hex_trace_frame, ptr %trace_frame, i32 0, i32 2\n  %trace_line = getelementptr %hex_trace_frame, ptr %trace_frame, i32 0, i32 5\n  %trace_root = alloca %ha_value_root, align {pointerAlign}\n  store %ha_value_root zeroinitializer, ptr %trace_root");
            }
            output.AppendLine($"  %rootframe = alloca %ha_root_frame, align {pointerAlign}\n  store %ha_root_frame zeroinitializer, ptr %rootframe, align {pointerAlign}");
            output.AppendLine($"  %roots = alloca [{roots} x ptr], align {pointerAlign}\n  store [{roots} x ptr] zeroinitializer, ptr %roots, align {pointerAlign}");
            output.AppendLine($"  %newroot = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {baseStack + m.MaxStack}");
            flow!.Prologue();
            for(int j=0;j<=m.MaxStack;j++)
                output.AppendLine($"  %callroot{j} = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {originalRoots+j}");
        }
        // Search frames are for catch/filter selection. A finally-only method
        // unwinds through explicit continuations and cannot select a handler.
        // Keep its GC frame and finally state, without spilling locals/IP to an
        // environment that no search callback can use.
        bool hasHandlers=outlinedFilter==null && m.Regions.Length!=0 &&
            (!optimizeManaged || m.Regions.Any(r=>r.Kind!=ExceptionRegionKind.Finally));
        int captureCount=m.Arguments.Length+m.Locals.Length;
        if (hasHandlers) output.AppendLine($"  %ehframe = alloca %ha_eh_frame, align {pointerAlign}\n  store %ha_eh_frame zeroinitializer, ptr %ehframe\n  %eh_ip = getelementptr %ha_eh_frame, ptr %ehframe, i32 0, i32 4\n  %environment = alloca [{Math.Max(1,captureCount*2)} x ptr], align {pointerAlign}");
        var aggregateRoots = new List<(string Slot,CliType Type)>();
        void Allocate(string slot, CliType t, int rootIndex)
        {
            if (t.Kind == TypeKind.ValueType && ReferencePaths(Layout(t)).Any()) aggregateRoots.Add((slot,t));
            if (outlinedFilter!=null) {
                output.AppendLine($"  %{slot}_capture = getelementptr ptr, ptr %environment, {SizeType} {rootIndex}\n  %{slot} = load ptr, ptr %{slot}_capture");
                if (t.IsByRef) output.AppendLine($"  %{slot}_owner_capture = getelementptr ptr, ptr %environment, {SizeType} {captureCount+rootIndex}\n  %{slot}_owner = load ptr, ptr %{slot}_owner_capture");
                return;
            }
            if (t.IsByRef) {
                output.AppendLine($"  %{slot} = alloca {{ ptr, ptr }}, align {pointerAlign}\n  store {{ ptr, ptr }} zeroinitializer, ptr %{slot}\n  %{slot}_owner = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {rootIndex}");
            }
            else if (t.IsReference) output.AppendLine($"  %{slot} = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {rootIndex}");
            else output.AppendLine($"  %{slot} = alloca {t.Llvm}, align {(t.Kind == TypeKind.ValueType ? Math.Max(pointerAlign,8) : t.Bits/8)}\n  store {t.Llvm} {t.Zero}, ptr %{slot}, align 4");
        }
        if(objects) {
            int contextVariable=AddDebug($"!DILocalVariable(name: \"{DebugContextName(m)}\", scope: !{subprogram}, file: !{file}, line: {firstLine}, type: !{referenceType}, flags: DIFlagArtificial)");
            output.AppendLine($"  %debug_context = alloca ptr, align {pointerAlign}\n  store ptr %ctx, ptr %debug_context\n  call void @llvm.dbg.declare(metadata ptr %debug_context, metadata !{contextVariable}, metadata !DIExpression()), !dbg !{startLoc}");
        }
        for (int i = 0; i < m.Arguments.Length; ++i)
        {
            var type = m.Arguments[i];
            Allocate($"arg{i}", type, i);
            if (outlinedFilter==null) output.AppendLine($"  store {type.Llvm} %a{i}, ptr %arg{i}, align {(type.IsReference ? pointerAlign : 4)}");
            if (outlinedFilter==null && type.IsByRef) output.AppendLine($"  %arg_owner{i} = extractvalue {{ ptr, ptr }} %a{i}, 1\n  store ptr %arg_owner{i}, ptr %arg{i}_owner");
            int sequence = m.IsStatic ? i + 1 : i;
            string name = !m.IsStatic && i == 0 ? "this" : metadata.GetMethodDefinition(m.Handle).GetParameters().Select(h => metadata.GetParameter(h))
                .Where(p => p.SequenceNumber == sequence).Select(p => metadata.GetString(p.Name)).FirstOrDefault() ?? $"arg{i}";
            Declare($"arg{i}", name, type, outlinedFilter==null ? i+1 : 0,i);
        }
        var localNames = new Dictionary<int, string>();
        if (pdb != null)
            foreach (var scope in pdb.GetLocalScopes(m.Handle))
                foreach (var h in pdb.GetLocalScope(scope).GetLocalVariables())
                { var local = pdb.GetLocalVariable(h); localNames.TryAdd(local.Index, pdb.GetString(local.Name)); }
        for (int i = 0; i < m.Locals.Length; ++i)
        {
            Allocate($"l{i}", m.Locals[i], m.Arguments.Length + i);
            Declare($"l{i}", localNames.GetValueOrDefault(i, $"local{i}"), m.Locals[i], 0,m.Arguments.Length+i);
        }
        if (hasHandlers) for (int i=0;i<captureCount;i++) {
            string slot=i<m.Arguments.Length ? "arg"+i : "l"+(i-m.Arguments.Length);
            var type=i<m.Arguments.Length ? m.Arguments[i] : m.Locals[i-m.Arguments.Length];
            output.AppendLine($"  %capture{i} = getelementptr ptr, ptr %environment, {SizeType} {i}\n  store ptr %{slot}, ptr %capture{i}\n  %capture_owner{i} = getelementptr ptr, ptr %environment, {SizeType} {captureCount+i}\n  store ptr {(type.IsByRef ? "%"+slot+"_owner" : "null")}, ptr %capture_owner{i}");
        }
        for (int i = 0; i < m.MaxStack; ++i)
        {
            output.AppendLine($"  %s{i} = alloca i32, align 4");
            if (body.Inputs.Values.Any(s => s.Any(t => t.Kind==TypeKind.MethodHandle))) output.AppendLine($"  %t{i} = alloca ptr, align {pointerAlign}");
            foreach (var numeric in body.Inputs.Values.SelectMany(s => s).Where(t => t.IsInteger && t.Bits==64 || t.IsFloat).GroupBy(t=>t.StackPrefix).Select(g=>g.First()))
                output.AppendLine($"  %{numeric.StackPrefix}{i} = alloca {numeric.Llvm}, align {numeric.Bits/8}");
            if (objects) output.AppendLine($"  %b{i} = alloca {{ ptr, ptr }}, align {pointerAlign}");
            if (objects) output.AppendLine($"  %p{i} = getelementptr [{roots} x ptr], ptr %roots, {SizeType} 0, {SizeType} {baseStack + i}");
        }
        foreach (var valueType in body.Inputs.Values.SelectMany(s => s).Where(t => t.Kind == TypeKind.ValueType).Distinct())
            for (int i=0;i<m.MaxStack;++i) {
                string slot=$"aggregate{i}_{valueType.Symbol}";
                output.AppendLine($"  %{slot} = alloca {valueType.Llvm}, align {Math.Max(pointerAlign,8)}\n  store {valueType.Llvm} zeroinitializer, ptr %{slot}");
                if (ReferencePaths(Layout(valueType)).Any()) aggregateRoots.Add((slot,valueType));
            }
        foreach (var instruction in m.Instructions.Where(i => i.Op == System.Reflection.Emit.OpCodes.Newobj && Intrinsic(i) == null && Target(i).Arguments[0].IsByRef)) {
            var valueType = Target(instruction).Arguments[0].Element!; string slot="newstruct" + instruction.Offset;
            output.AppendLine($"  %{slot} = alloca {valueType.Llvm}, align {Math.Max(pointerAlign,8)}\n  store {valueType.Llvm} zeroinitializer, ptr %{slot}");
            if (ReferencePaths(Layout(valueType)).Any()) aggregateRoots.Add((slot,valueType));
        }
        // Where the static storage of a class is, once this call of the method has made sure that the class is
        // initialized. The storage does not move and lives as long as the context, and an initialized class stays
        // initialized, so the first access in a call asks the runtime and the later ones read this slot: a loop
        // over a static field does not call the runtime for every element.
        var staticSlots = new Dictionary<string,string>();
        if (objects) foreach (var access in m.Instructions.Where(i => body.Inputs.ContainsKey(i.Offset) && (outlinedFilter!=null || exceptionModel.FilterAt(i.Offset)==null)
            && i.Op.Name is "ldsfld" or "stsfld" or "ldsflda" && NativeIntegerConstant(i)==null && !(i.Op.Name=="ldsfld" && IsStringEmpty(i))))
        {
            string symbol = StaticField(access).Layout.Symbol;
            if (!staticSlots.ContainsKey(symbol)) { string slot = "static_storage" + staticSlots.Count; staticSlots.Add(symbol,slot); output.AppendLine($"  %{slot} = alloca ptr, align {pointerAlign}\n  store ptr null, ptr %{slot}"); }
        }
        if (aggregateRoots.Count>4096) throw new CompilationException("Aggregate root budget exceeded (4096)");
        for (int i=0;i<aggregateRoots.Count;++i) output.AppendLine($"  %valueroot{i} = alloca %ha_value_root, align {pointerAlign}\n  store %ha_value_root zeroinitializer, ptr %valueroot{i}");
        bool needsInitialization = objects && outlinedFilter==null && InitializeOnMethodEntry(m) && statics.TryGetValue(MethodOwner(metadata.GetMethodDefinition(m.Handle).GetDeclaringType(),m.Generic),out _) && metadata.GetString(metadata.GetMethodDefinition(m.Handle).Name) != ".cctor";
        if (registerRoots)
        {
            output.AppendLine($"  %registered = call i32 @ha_roots_push(ptr %ctx, ptr %rootframe, ptr %roots, {SizeType} {roots})");
            output.AppendLine("  %registered_ok = icmp eq i32 %registered, 0");
            if (m.Symbol == "ha_entry")
            {
                output.AppendLine($"  %abi = load i32, ptr @ha_runtime_abi_5_ptr{pointerBits}\n  %abi_ok = icmp eq i32 %abi, 5\n  %numeric_abi = load i32, ptr @ha_numeric_abi_1\n  %numeric_ok = icmp eq i32 %numeric_abi, 1\n  %abi_ready = and i1 %abi_ok, %numeric_ok\n  %entry_ok = and i1 %abi_ready, %registered_ok\n  br i1 %entry_ok, label %eh_entry, label %fault");
            }
            else output.AppendLine("  br i1 %registered_ok, label %eh_entry, label %fault");
            output.AppendLine("eh_entry:");
            if(stackTraceEnabled)output.AppendLine("  %trace_status = call i32 @ha_value_root_push(ptr %ctx, ptr %trace_root, ptr %rootframe, ptr %trace_frame, ptr @hex_trace_frame_type)\n  %trace_ok = icmp eq i32 %trace_status, 0\n  br i1 %trace_ok, label %trace_ready, label %fault\ntrace_ready:");
            for (int i=0;i<aggregateRoots.Count;++i) {
                var root=aggregateRoots[i];
                output.AppendLine($"  %vrstatus{i} = call i32 @ha_value_root_push(ptr %ctx, ptr %valueroot{i}, ptr %rootframe, ptr %{root.Slot}, ptr {TypeInfo(root.Type)})\n  %vrok{i} = icmp eq i32 %vrstatus{i}, 0\n  br i1 %vrok{i}, label %value_root_next{i}, label %fault\nvalue_root_next{i}:");
            }
            if (hasHandlers) output.AppendLine($"  %eh_registered = call i32 @ha_eh_push(ptr %ctx, ptr %ehframe, ptr %rootframe, ptr @{m.Symbol}_search, ptr %environment)\n  %eh_registered_ok = icmp eq i32 %eh_registered, 0\n  br i1 %eh_registered_ok, label %eh_ready, label %fault\neh_ready:");
            if (outlinedFilter!=null) output.AppendLine("  store ptr %filter_exception, ptr %p0");
        }
        if(objects) {
            output.AppendLine("  %incoming_exception = call ptr @ha_exception_pending(ptr %ctx)\n  %incoming_clear = icmp eq ptr %incoming_exception, null");
            if(borrowed) {
                // A precondition of this private managed ABI, checked at every
                // native boundary and maintained by explicit exceptional edges.
                output.AppendLine($"  call void @llvm.assume(i1 %incoming_clear)\n  br label %{(needsInitialization ? "eh_initialize" : "il"+firstOffset)}");
            } else output.AppendLine($"  br i1 %incoming_clear, label %{(needsInitialization ? "eh_initialize" : "il"+firstOffset)}, label %eh_unhandled");
        } else output.AppendLine($"  br label %{(needsInitialization ? "eh_initialize" : "il"+firstOffset)}");
        if (needsInitialization)
        {
            // Initialization is outside the method body and its own handlers.
            var staticLayout = statics[MethodOwner(metadata.GetMethodDefinition(m.Handle).GetDeclaringType(),m.Generic)];
            output.AppendLine($"eh_initialize:\n  %initialized_storage = call ptr @{staticLayout.Symbol}_init(ptr %ctx)\n{(staticSlots.TryGetValue(staticLayout.Symbol,out var entrySlot) ? $"  store ptr %initialized_storage, ptr %{entrySlot}\n" : "")}  %initialized_pending = call ptr @ha_exception_pending(ptr %ctx)\n  %initialized_ok = icmp eq ptr %initialized_pending, null\n  br i1 %initialized_ok, label %il0, label %eh_unhandled");
        }

        int temp = 0;
        foreach (var ins in m.Instructions.Where(i => body.Inputs.ContainsKey(i.Offset) && (outlinedFilter!=null || exceptionModel.FilterAt(i.Offset)==null)))
        {
            var stack = body.Inputs[ins.Offset].ToList();
            string n = ins.Op.Name!;
            var point = points.LastOrDefault(p => p.Offset <= ins.Offset);
            int line = point.StartLine > 0 ? point.StartLine : firstLine;
            int activeScope=lexicalScopes.Where(s => s.Start<=ins.Offset && ins.Offset<s.End).OrderBy(s => s.End-s.Start).Select(s => s.Id).DefaultIfEmpty(subprogram).First();
            int location = AddDebug($"!DILocation(line: {line}, column: {Math.Max(1, point.StartColumn)}, scope: !{activeScope})");
            output.AppendLine($"il{ins.Offset}: ; IL_{ins.Offset:x4} {n}");
            if(stackTraceEnabled)output.AppendLine($"  store i32 {ins.Offset}, ptr %trace_ip\n  store i32 {(points.Length>0?line:0)}, ptr %trace_line");
            if (hasHandlers) output.AppendLine($"  store i32 {ins.Offset}, ptr %eh_ip");
            string Fresh() => $"%v{temp++}";
            void Line(string text) => output.AppendLine($"  {text}, !dbg !{location}");
            UsbPointAt(output,m.Symbol,source,line,location);
            string Load(string slot, CliType type)
            {
                string value = Fresh(); Line($"{value} = load {type.Llvm}, ptr %{slot}, align {(type.IsReference ? pointerAlign : 4)}"); return value;
            }
            void Store(string slot, CliType type, string value)
            {
                Line($"store {type.Llvm} {value}, ptr %{slot}, align {(type.IsReference || type.IsByRef ? pointerAlign : 4)}");
                if (type.IsByRef) {
                    string owner = Fresh(); Line($"{owner} = extractvalue {{ ptr, ptr }} {value}, 1");
                    string ownerSlot = slot.StartsWith('b') ? "p" + slot[1..] : slot + "_owner";
                    Line($"store ptr {owner}, ptr %{ownerSlot}");
                }
            }
            string ByRef(string address,string owner)
            {
                string pair = Fresh(), result = Fresh(); Line($"{pair} = insertvalue {{ ptr, ptr }} zeroinitializer, ptr {address}, 0");
                Line($"{result} = insertvalue {{ ptr, ptr }} {pair}, ptr {owner}, 1"); return result;
            }
            string RefAddress(string value) { string address = Fresh(); Line($"{address} = extractvalue {{ ptr, ptr }} {value}, 0"); return address; }
            string RefOwner(string value) { string owner = Fresh(); Line($"{owner} = extractvalue {{ ptr, ptr }} {value}, 1"); return owner; }
            (CliType Type, string Value) Pop()
            {
                int index = stack.Count - 1;
                var type = stack[index]; stack.RemoveAt(index);
                if (type.Kind == TypeKind.DataHandle) return (type, "@" + blobs[type.Token].Symbol);
                string slot = type.Kind == TypeKind.ValueType ? $"aggregate{index}_{type.Symbol}" : type.StackPrefix + index;
                string value = Load(slot, type);
                if (type.IsReference) Store(slot, type, "null");
                if (type.IsByRef) Line($"store ptr null, ptr %p{index}");
                if (type.Kind == TypeKind.ValueType) Line($"store {type.Llvm} zeroinitializer, ptr %{slot}");
                return (type, value);
            }
            void Push(CliType type, string value)
            {
                if (type.Kind == TypeKind.DataHandle) { stack.Add(type); return; }
                value=NormalizeStorageValue(type,value,Fresh,Line);
                Store(type.Kind == TypeKind.ValueType ? $"aggregate{stack.Count}_{type.Symbol}" : type.StackPrefix + stack.Count, type, value); stack.Add(type.StackType);
            }
            void CheckNotNull(string value, int kind = 3, int operation = 0)
            {
                string ok = Fresh(), label = "nonnull" + temp++;
                Line($"{ok} = icmp ne ptr {value}, null"); Line($"br i1 {ok}, label %{label}, label %{flow!.Failure(ins.Offset, kind, operation)}"); output.AppendLine(label + ":");
            }
            void CheckNonnegative(string value)
            {
                string ok = Fresh(), label = "nonnegative" + temp++;
                Line($"{ok} = icmp sge i32 {value}, 0"); Line($"br i1 {ok}, label %{label}, label %{flow!.Failure(ins.Offset, 12)}"); output.AppendLine(label + ":");
            }
            void CheckPending()
            {
                if (!objects) return;
                string pending = Fresh(), ok = Fresh(), label = "exception_clear" + temp++;
                Line($"{pending} = call ptr @ha_exception_pending(ptr %ctx)"); Line($"{ok} = icmp eq ptr {pending}, null");
                Line($"br i1 {ok}, label %{label}, label %{flow!.Exceptional(ins.Offset)}"); output.AppendLine(label + ":");
            }
            string ReadLength(string sequence, bool checkNull = true)
            {
                if (checkNull) CheckNotNull(sequence);
                string address = Fresh(), length = Fresh();
                Line($"{address} = getelementptr %ha_sequence, ptr {sequence}, i32 0, i32 1");
                Line($"{length} = load i32, ptr {address}, align 4"); CheckNonnegative(length);
                return length;
            }
            string ArrayData(string sequence) {
                string info=Fresh(),field=Fresh(),size=Fresh(),data=Fresh();
                Line($"{info} = load ptr, ptr {sequence}, align {pointerAlign}");
                Line($"{field} = getelementptr %ha_type_info, ptr {info}, i32 0, i32 1");
                Line($"{size} = load i32, ptr {field}, align 4");
                Line($"{data} = getelementptr i8, ptr {sequence}, i32 {size}"); return data;
            }
            string BoundedArrayIndex(CliType type,string index,int failureKind)
            {
                if(!type.IsNativeInteger || type.Bits==32)return index;
                string valid=Fresh(),label="native_index"+temp++,narrow=Fresh();
                Line($"{valid} = icmp ule i64 {index},2147483647");Line($"br i1 {valid},label %{label},label %{flow!.Failure(ins.Offset,failureKind)}");output.AppendLine(label+":");
                Line($"{narrow} = trunc i64 {index} to i32");return narrow;
            }
            string ElementAddress(string sequence, string index, string storage, bool checkNull = true,CliType? indexType=null)
            {
                string length = ReadLength(sequence, checkNull), valid = Fresh(), label = "indexvalid" + temp++;
                if(indexType!=null)index=BoundedArrayIndex(indexType,index,4);
                // Unsigned comparison rejects negative Int32 indices as well.
                Line($"{valid} = icmp ult i32 {index}, {length}"); Line($"br i1 {valid}, label %{label}, label %{flow!.Failure(ins.Offset, 4)}"); output.AppendLine(label + ":");
                string data = ArrayData(sequence), address = Fresh();
                Line($"{address} = getelementptr {storage}, ptr {data}, i32 {index}"); return address;
            }
            string Call(MethodModel target, IReadOnlyList<string> values)
            {
                // Pop has consumed IL operands, but callees (including native GC
                // hooks) may collect before returning. Keep their owners rooted.
                var retained=new List<int>();
                if(objects && registerRoots) for(int j=0;j<target.Arguments.Length;j++) {
                    var t=target.Arguments[j];
                    if(t.IsReference || t.IsByRef) {
                        string owner=t.IsByRef ? RefOwner(values[j]) : values[j];
                        Line($"store ptr {owner}, ptr %callroot{j}"); retained.Add(j);
                    }
                }
                var actualValues = values.ToArray();
                bool rawNative=target.Native && !target.Marshalled;
                if (rawNative) for (int j=0;j<target.Arguments.Length;j++) if (target.Arguments[j].Kind == TypeKind.Array) {
                    CheckNotNull(actualValues[j]); actualValues[j]=ArrayData(actualValues[j]);
                }
                if (rawNative) for (int j=0;j<target.Arguments.Length;j++) if (target.Arguments[j].IsByRef) {
                    actualValues[j]=RefAddress(actualValues[j]);
                    if(target.Arguments[j].Element!.Bits==64) {
                        string address=Fresh(), alignment=Fresh(), valid=Fresh(), label="native_aligned"+temp++;
                        Line($"{address} = ptrtoint ptr {actualValues[j]} to {SizeType}"); Line($"{alignment} = and {SizeType} {address}, 7"); Line($"{valid} = icmp eq {SizeType} {alignment}, 0");
                        Line($"br i1 {valid}, label %{label}, label %{flow!.Failure(ins.Offset,6)}"); output.AppendLine(label+":");
                    }
                }
                var args = target.Arguments.Zip(actualValues, (t, v) => $"{(rawNative ? NativeType(t) : t.Llvm)} {v}").ToList();
                if (objects && !rawNative) args.Insert(0, "ptr %ctx");
                string symbol = ins.Op == System.Reflection.Emit.OpCodes.Callvirt && IsVirtual(target) && !target.Arguments[0].IsByRef ? target.Symbol + "_dispatch" : target.Symbol;
                if(target.Marshalled)symbol=MarshalImportName(target);
                string call = $"call {target.Signature.ReturnType.Llvm} @{symbol}({string.Join(", ", args)})";
                string result=target.Signature.ReturnType==CliType.Void ? "" : Fresh();
                Line(result.Length==0 ? call : $"{result} = {call}"); CheckPending();
                foreach(int j in retained) Line($"store ptr null, ptr %callroot{j}");
                return result;
            }
            bool terminated = false;
            if (n.StartsWith("ldarga") || n.StartsWith("ldloca"))
            {
                bool arg = n.StartsWith("ldarga"); int i = VariableIndex(ins,arg ? "ldarga" : "ldloca");
                var type = arg ? m.Arguments[i] : m.Locals[i];
                Push(new(TypeKind.ByRef,Element:type),ByRef("%" + (arg ? "arg" : "l") + i,"null"));
            }
            else if (n.StartsWith("ldind") || n.StartsWith("stind") || n is "ldobj" or "stobj" or "initobj")
            {
                bool store = n.StartsWith("st") || n == "initobj";
                var value = store && n != "initobj" ? Pop() : default; var pointer = Pop();
                string address = RefAddress(pointer.Value); var element = pointer.Type.Element!;
                int bytes = element.IsReference ? pointerAlign : element.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean ? 1 : element.Kind is TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16 ? 2 : element.Bits/8;
                string storage = element.Kind == TypeKind.ValueType || element.IsFloat ? element.Llvm : element.IsReference ? "ptr" : "i" + (bytes*8);
                if (store) {
                    string data = n == "initobj" ? element.Zero : value.Value;
                    if (n != "initobj" && bytes < 4 && !element.IsReference) { string small = Fresh(); Line($"{small} = trunc i32 {data} to {storage}"); data = small; }
                    Line($"store {storage} {data}, ptr {address}, align {Math.Min(pointerAlign,bytes)}");
                } else {
                    string data = Fresh(); Line($"{data} = load {storage}, ptr {address}, align {Math.Min(pointerAlign,bytes)}");
                    if (bytes < 4 && !element.IsReference) { string expanded = Fresh(); Line($"{expanded} = {(element.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} {storage} {data} to i32"); data = expanded; }
                    Push(element,data);
                }
            }
            else if (n == "ldelema") {
                var index = Pop(); var array = Pop(); var element = array.Type.Element!;
                string storage=ElementStorage(element);
                string address = ElementAddress(array.Value,index.Value,storage,indexType:index.Type);
                if(element.IsReference && !ReadOnlyArrayAddress(m,ins)) {
                    string exact=Fresh(),ok=Fresh(),label="array_exact"+temp++,bad="array_mismatch"+temp++;
                    Line($"{exact} = call i32 @ha_object_type_equals(ptr {array.Value}, ptr {TypeInfo(array.Type)})");Line($"{ok} = icmp ne i32 {exact}, 0");
                    Line($"br i1 {ok}, label %{label}, label %{bad}");output.AppendLine(bad+":");Line("call void @ha_array_mismatch(ptr %ctx)");Line($"br label %{flow!.Exceptional(ins.Offset)}");output.AppendLine(label+":");
                }
                Push(new(TypeKind.ByRef,Element:element),ByRef(address,array.Value));
            }
            else if (n is "ldftn" or "ldvirtftn") {
                var method=Target(ins);string pointer="@"+DelegatePointerSymbol(method);
                if(n=="ldvirtftn"){
                    var receiver=Pop();CheckNotNull(receiver.Value);
                    if(IsVirtual(method) && !method.Arguments[0].IsByRef){pointer=Fresh();Line($"{pointer} = call ptr @{method.Symbol}_delegate_resolve(ptr %ctx,ptr {receiver.Value})");CheckPending();}
                }
                Push(new(TypeKind.MethodHandle,Token:System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(method.Identity)),pointer);
            }
            else if (n is "ldc.r4" or "ldc.r8") {
                var type=n=="ldc.r4" ? CliType.Single : CliType.Double;
                long bits=n=="ldc.r4" ? BitConverter.DoubleToInt64Bits(BitConverter.Int32BitsToSingle((int)ins.WideOperand)) : ins.WideOperand;
                Push(type,"0x"+unchecked((ulong)bits).ToString("X16"));
            }
            else if (n == "ldc.i8") Push(CliType.Int64, ins.WideOperand.ToString(System.Globalization.CultureInfo.InvariantCulture));
            else if (n.StartsWith("ldc.i4"))
            {
                int value = n == "ldc.i4.m1" ? -1 : n.Length == 8 && char.IsDigit(n[^1]) ? n[^1] - '0' : ins.Operand;
                Push(CliType.Int32, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            else if (n == "ldnull") Push(CliType.Null, "null");
            else if (n == "ldtoken") {
                var tokenType=DataToken(ins);
                if(tokenType.Kind==TypeKind.DataHandle)Push(tokenType, "");
                else{var factory=TypeTokenFactory(ins);string value=Call(factory.Factory,[factory.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]);Push(tokenType,value);}
            }
            else if (objects && NativeIntegerConstant(ins) is {} nativeConstant) Push(nativeConstant.Type,nativeConstant.Value);
            else if (n == "ldstr" || (n == "ldsfld" && IsStringEmpty(ins)))
            {
                string text = n == "ldstr" ? Literal(ins) : "";
                string value = Fresh(); Line($"{value} = call ptr @ha_string_literal(ptr %ctx, ptr @{literals[text]}, i32 {text.Length})");
                CheckNotNull(value, 0); Push(CliType.String, value);
            }
            else if (n is "ldsfld" or "stsfld" or "ldsflda")
            {
                var field = StaticField(ins);
                string storage = Fresh(), address = Fresh();
                if (staticSlots.TryGetValue(field.Layout.Symbol,out var storageSlot))
                {
                    string known = Fresh(), have = Fresh(), asked = Fresh(), ask = "static_ask" + temp++, ready = "static_ready" + temp++;
                    Line($"{known} = load ptr, ptr %{storageSlot}"); Line($"{have} = icmp ne ptr {known}, null");
                    Line($"br i1 {have}, label %{ready}, label %{ask}"); output.AppendLine(ask + ":");
                    Line($"{asked} = call ptr @{field.Layout.Symbol}_init(ptr %ctx)"); CheckPending();
                    Line($"store ptr {asked}, ptr %{storageSlot}"); Line($"br label %{ready}"); output.AppendLine(ready + ":");
                    Line($"{storage} = load ptr, ptr %{storageSlot}");
                }
                else { Line($"{storage} = call ptr @{field.Layout.Symbol}_init(ptr %ctx)"); CheckPending(); }
                var value = n == "stsfld" ? Pop() : default;
                Line($"{address} = getelementptr %{field.Layout.Symbol}, ptr {storage}, i32 0, i32 {field.Index}");
                if (n == "stsfld") Line($"store {field.Type.Llvm} {value.Value}, ptr {address}");
                else if (n == "ldsflda") Push(new(TypeKind.ByRef,Element:field.Type),ByRef(address,storage));
                else { string loaded = Fresh(); Line($"{loaded} = load {field.Type.Llvm}, ptr {address}"); Push(field.Type,loaded); }
            }
            else if (n == "newarr")
            {
                var type = NewArrayType(ins);var operand=Pop();string length = BoundedArrayIndex(operand.Type,operand.Value,9), value = Fresh();
                Line($"{value} = call ptr @ha_array_new(ptr %ctx, ptr @{arrays[type]}, i32 {length})"); CheckNotNull(value, 0, 1); Push(type, value);
            }
            else if (n == "ldlen")
            {
                var array = Pop(); Push(CliType.Int32, ReadLength(array.Value));
            }
            else if (n.StartsWith("ldelem") || n.StartsWith("stelem"))
            {
                bool store = n.StartsWith("stelem");
                var value = store ? Pop() : default;
                var index = Pop(); var array = Pop(); var element = ArrayElement(array.Type, ins);
                int bytes = element.Kind==TypeKind.ValueType ? pointerAlign : ElementBytes(element); string storage=ElementStorage(element);
                string address = ElementAddress(array.Value, index.Value, storage,indexType:index.Type);
                if (store)
                {
                    if(element.IsReference) {Line($"call void @ha_array_store_check(ptr %ctx, ptr {array.Value}, ptr {value.Value})");CheckPending();}
                    string data = value.Value;
                    if (!element.IsReference && element.Kind!=TypeKind.ValueType && bytes < 4) { data = Fresh(); Line($"{data} = trunc i32 {value.Value} to {storage}"); }
                    Line($"store {storage} {data}, ptr {address}, align {Math.Min(pointerAlign,bytes)}");
                }
                else
                {
                    string data = Fresh(); Line($"{data} = load {storage}, ptr {address}, align {Math.Min(pointerAlign,bytes)}");
                    if (!element.IsReference && element.Kind!=TypeKind.ValueType && bytes < 4) { string expanded = Fresh(); Line($"{expanded} = {(element.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} {storage} {data} to i32"); data = expanded; }
                    Push(element, data);
                }
            }
            else if (LoadArg(n)) { int i = VariableIndex(ins, "ldarg"); Push(m.Arguments[i], Load($"arg{i}", m.Arguments[i])); }
            else if (LoadLocal(n)) { int i = VariableIndex(ins, "ldloc"); Push(m.Locals[i], Load($"l{i}", m.Locals[i])); }
            else if (StoreLocal(n)) { var value = Pop(); Store($"l{VariableIndex(ins, "stloc")}", value.Type, value.Value); }
            else if (StoreArg(n)) { var value = Pop(); Store($"arg{VariableIndex(ins, "starg")}", value.Type, value.Value); }
            else if (NumericInstruction(n)) EmitNumeric(ins,Pop,Push,Line,Fresh,label => output.AppendLine(label+":"),kind => flow!.Failure(ins.Offset,kind));
            else if (n == "dup") { var v = Pop(); Push(v.Type, v.Value); Push(v.Type, v.Value); }
            else if (n == "pop") Pop();
            else if (n is "ldfld" or "stfld" or "ldflda")
            {
                var field = Field(ins);
                var value = n == "stfld" ? Pop() : default;
                var owner = Pop();
                if (owner.Type.Kind == TypeKind.ValueType) {
                    if (n != "ldfld") throw new CompilationException("Struct field mutation requires byref");
                    string extracted = Fresh(); Line($"{extracted} = extractvalue {owner.Type.Llvm} {owner.Value}, {field.Index}"); Push(field.Type,extracted);
                    Line($"br label %il{ins.Next}"); continue;
                }
                string receiver = owner.Type.IsByRef ? RefAddress(owner.Value) : owner.Value; CheckNotNull(receiver);
                string address = Fresh(); Line($"{address} = getelementptr %{field.Owner.Symbol}, ptr {receiver}, i32 0, i32 {field.Index}");
                if (n == "stfld") Line($"store {field.Type.Llvm} {value.Value}, ptr {address}, align {(field.Type.IsReference ? pointerAlign : 4)}");
                else if (n == "ldflda") Push(new(TypeKind.ByRef,Element:field.Type),ByRef(address,owner.Type.IsByRef ? RefOwner(owner.Value) : owner.Value));
                else { string v = Fresh(); Line($"{v} = load {field.Type.Llvm}, ptr {address}, align {(field.Type.IsReference ? pointerAlign : 4)}"); Push(field.Type, v); }
            }
            else if (n is "call" or "callvirt" or "newobj" && Intrinsic(ins) is { } intrinsic)
            {
                var callbackMethod=intrinsic.Special=="delegate_new" ? methods[System.Reflection.Metadata.Ecma335.MetadataTokens.MethodDefinitionHandle(stack[^1].Token)] : null;
                var values = new string[intrinsic.Arguments.Length];
                CliType? dataHandle = intrinsic.Special == "initialize" ? stack[^1] : null;
                for (int j = values.Length - 1; j >= 0; --j) values[j] = Pop().Value;
                // Constrained boxing can collect after Pop cleared the IL roots.
                var constrainedRoots=new List<int>();
                if(intrinsic.Special=="constrained_box" && registerRoots)
                    for(int j=0;j<values.Length;j++) {
                        var type=intrinsic.Arguments[j];
                        if(type.IsReference || type.IsByRef) {
                            Line($"store ptr {(type.IsByRef?RefOwner(values[j]):values[j])}, ptr %callroot{j}");
                            constrainedRoots.Add(j);
                        }
                    }
                if (intrinsic.Receiver && intrinsic.Special is not ("bool_string" or "char_string" or "integer_string" or "enum_string" or "nullable_instance" or "scalar_string" or "type_metadata_known" or "primitive_equals" or "primitive_compare") && !intrinsic.Special.StartsWith("constrained_") && !intrinsic.Special.StartsWith("native_")) CheckNotNull(values[0]);
                if(intrinsic.Special.StartsWith("interlocked_")) {
                    string address=RefAddress(values[0]);CheckNotNull(address);string atomicResult=Fresh();
                    if(intrinsic.Special=="interlocked_CompareExchange"){
                        string pair=Fresh();Line($"{pair} = cmpxchg ptr {address}, i32 {values[2]}, i32 {values[1]} seq_cst seq_cst, align 4");Line($"{atomicResult} = extractvalue {{ i32, i1 }} {pair}, 0");
                    } else {
                        bool increment=intrinsic.Special=="interlocked_Increment",decrement=intrinsic.Special=="interlocked_Decrement";
                        Line($"{atomicResult} = atomicrmw {(increment?"add":decrement?"sub":"xchg")} ptr {address}, i32 {(increment || decrement?"1":values[1])} seq_cst, align 4");
                        if(increment || decrement){string updated=Fresh();Line($"{updated} = {(increment?"add":"sub")} i32 {atomicResult}, 1");atomicResult=updated;}
                    }
                    Push(CliType.Int32,atomicResult);Line($"br label %il{ins.Next}");continue;
                }
                if(intrinsic.Special is "primitive_equals" or "primitive_compare") {
                    var type=intrinsic.Arguments[0].Element!;string address=RefAddress(values[0]);CheckNotNull(address);
                    string left=Fresh();int width=type.Kind is TypeKind.Byte or TypeKind.SByte?8:type.Kind is TypeKind.Int16 or TypeKind.UInt16?16:0;
                    Line($"{left} = load {(width==0?type.Llvm:"i"+width)},ptr {address},align 1");
                    if(width!=0){string extended=Fresh();Line($"{extended} = {(type.Kind is TypeKind.SByte or TypeKind.Int16?"sext":"zext")} i{width} {left} to i32");left=extended;}
                    left=NormalizeStorageValue(type,left,Fresh,Line);string right=NormalizeStorageValue(type,values[1],Fresh,Line);
                    string same=Fresh();Line($"{same} = {(type.IsFloat?"fcmp oeq":"icmp eq")} {type.Llvm} {left},{right}");
                    string? nx=null,ny=null;
                    if(type.IsFloat){nx=Fresh();ny=Fresh();string both=Fresh(),equal=Fresh();Line($"{nx} = fcmp uno {type.Llvm} {left},{left}");Line($"{ny} = fcmp uno {type.Llvm} {right},{right}");Line($"{both} = and i1 {nx},{ny}");Line($"{equal} = or i1 {same},{both}");same=equal;}
                    string comparisonResult=Fresh();
                    if(intrinsic.Special=="primitive_equals")Line($"{comparisonResult} = zext i1 {same} to i32");
                    else {
                        string less=Fresh();Line($"{less} = {(type.IsFloat?"fcmp olt":(type.Kind is TypeKind.Byte or TypeKind.UInt16 or TypeKind.UInt32 or TypeKind.UInt64)?"icmp ult":"icmp slt")} {type.Llvm} {left},{right}");
                        if(type.IsFloat){string notny=Fresh(),nanless=Fresh(),ordered=Fresh();Line($"{notny} = xor i1 {ny},true");Line($"{nanless} = and i1 {nx},{notny}");Line($"{ordered} = or i1 {less},{nanless}");less=ordered;}
                        string unequal=Fresh();Line($"{unequal} = select i1 {less},i32 -1,i32 1");Line($"{comparisonResult} = select i1 {same},i32 0,i32 {unequal}");
                    }
                    Push(intrinsic.Result,comparisonResult);Line($"br label %il{ins.Next}");continue;
                }
                if (intrinsic.Runtime is "ha_string_from_array" or "ha_string_from_chars") CheckNotNull(values[0], 7);
                var args = intrinsic.Arguments.Zip(values, (t, v) => $"{t.Llvm} {v}").ToList();
                args.Insert(0, "ptr %ctx");
                if(intrinsic.Special=="bool_string") {
                    string address=RefAddress(values[0]);CheckNotNull(address);
                    string value=Fresh(),truth=Fresh(),chars=Fresh(),length=Fresh();
                    Line($"{value} = load i8,ptr {address},align 1");Line($"{truth} = icmp ne i8 {value},0");
                    Line($"{chars} = select i1 {truth},ptr @{literals["True"]},ptr @{literals["False"]}");
                    Line($"{length} = select i1 {truth},i32 4,i32 5");
                    args=["ptr %ctx","ptr "+chars,"i32 "+length];
                }
                if(intrinsic.Special=="char_string") {
                    string address=RefAddress(values[0]);CheckNotNull(address);string narrow=Fresh(),value=Fresh();
                    Line($"{narrow} = load i16,ptr {address},align 1");Line($"{value} = zext i16 {narrow} to i32");
                    args=["ptr %ctx","i32 "+value,"i32 1"];
                }
                if(intrinsic.Special=="char_string_value")args=["ptr %ctx","i32 "+values[0],"i32 1"];
                if (intrinsic.Special=="delegate_new") args=["ptr %ctx","ptr "+TypeInfo(intrinsic.Result),"ptr "+values[0],"ptr "+values[1],"i32 "+DelegateSignature(intrinsic.Result).Parameters.Length,"i32 "+(callbackMethod!.IsStatic ? 1 : 0)];
                if (intrinsic.Special=="integer_string") {
                    var type=intrinsic.Arguments[0].Element!;string address=RefAddress(values[0]);CheckNotNull(address);
                    int width=type.Kind is TypeKind.Byte or TypeKind.SByte?8:type.Kind is TypeKind.Int16 or TypeKind.UInt16?16:0;
                    string number=Fresh();Line($"{number} = load {(width==0?type.Llvm:"i"+width)},ptr {address},align {(width==0?4:1)}");
                    if(width!=0){string extended=Fresh();Line($"{extended} = {(type.Kind is TypeKind.SByte or TypeKind.Int16?"sext":"zext")} i{width} {number} to i32");number=extended;}
                    if(type==CliType.UInt32){string wide=Fresh();Line($"{wide} = zext i32 {number} to i64");number=wide;}
                    args=["ptr %ctx",(type==CliType.UInt32?"i64":type.Llvm)+" "+number];
                }
                if(intrinsic.Special=="type_metadata_known"){
                    var type=intrinsic.Arguments[0].Element!;string address=RefAddress(values[0]);CheckNotNull(address);
                    if(NullableElement(type)!=null){
                        int has=Layout(type).Fields.Single(f=>f.Name=="hasValue").Index;
                        string field=Fresh(),present=Fresh(),ok=Fresh(),label="nullable_type"+temp++;
                        Line($"{field} = getelementptr {type.Llvm},ptr {address},i32 0,i32 {has}");Line($"{present} = load i32,ptr {field},align 4");Line($"{ok} = icmp ne i32 {present},0");Line($"br i1 {ok},label %{label},label %{flow!.Failure(ins.Offset,3)}");output.AppendLine(label+":");
                    }
                    args=["ptr %ctx","i32 "+intrinsic.ExceptionKind];
                }
                if(intrinsic.Special=="scalar_string"){
                    var type=intrinsic.Arguments[0].Element!;string address=RefAddress(values[0]);CheckNotNull(address);string number=Fresh();
                    int width=type.Kind is TypeKind.Byte or TypeKind.SByte?8:type.Kind is TypeKind.Int16 or TypeKind.UInt16?16:0;
                    Line($"{number} = load {(width==0?type.Llvm:"i"+width)},ptr {address},align {(width==0?4:1)}");
                    if(width!=0){string extended=Fresh();Line($"{extended} = {(type.Kind is TypeKind.SByte or TypeKind.Int16?"sext":"zext")} i{width} {number} to i32");number=extended;}
                    args=["ptr %ctx",type.Llvm+" "+number,"ptr "+(values.Length>1?values[1]:"null")];
                }
                if(intrinsic.Special.StartsWith("constrained_") && intrinsic.Special!="constrained_enum_hasflag") {
                    var receiver=intrinsic.Arguments[0].Element!;string address=RefAddress(values[0]);CheckNotNull(address);
                    if(intrinsic.Special!="constrained_local") {
                        string payload=Fresh();Line($"{payload} = load {receiver.Llvm}, ptr {address}, align {pointerAlign}");
                        string instance=payload;
                        if(intrinsic.Special=="constrained_box") {
                            instance=Fresh();Line($"{instance} = call ptr @ha_alloc(ptr %ctx, ptr @{BoxSymbol(receiver)}_info)");CheckNotNull(instance,0);Line($"store ptr {instance}, ptr %newroot");
                            string target=Fresh();Line($"{target} = getelementptr %{BoxSymbol(receiver)}, ptr {instance}, i32 0, i32 1");Line($"store {receiver.Llvm} {payload}, ptr {target}, align {pointerAlign}");
                        } else CheckNotNull(instance);
                        args=["ptr %ctx","ptr "+instance,..intrinsic.Arguments.Skip(1).Zip(values.Skip(1),(type,value)=>type.Llvm+" "+value)];
                        if(intrinsic.Runtime=="ha_enum_object_string")args.Add("ptr null");
                    }
                }
                if (intrinsic.Special=="arraycopy3") args=["ptr %ctx","ptr "+values[0],"i32 0","ptr "+values[1],"i32 0","i32 "+values[2]];
                if (intrinsic.Special=="enum_string") {
                    var type=intrinsic.Arguments[0].Element!;
                    string value=Fresh();Line($"{value} = load {type.Llvm}, ptr {RefAddress(values[0])}, align 4");
                    if(type.Bits!=64) {string wide=Fresh();Line($"{wide} = zext i32 {value} to i64");value=wide;}
                    args=["ptr %ctx","i64 "+value,"ptr "+(values.Length>1?values[1]:"null")];
                }
                if (intrinsic.Special=="enum_object_string" && values.Length==1) args.Add("ptr null");
                if (intrinsic.Special=="arraycopy5") args=["ptr %ctx","ptr "+values[0],"i32 "+values[1],"ptr "+values[2],"i32 "+values[3],"i32 "+values[4]];
                if (intrinsic.Special=="arraycopyto") {
                    string length=ReadLength(values[0],false);
                    args=["ptr %ctx","ptr "+values[0],"i32 0","ptr "+values[1],"i32 "+values[2],"i32 "+length];
                }
                if (intrinsic.Special == "object") args.Add("ptr @ha_base_object_info");
                bool exceptionInit = intrinsic.Special.EndsWith("_init");
                string? exceptionReceiver = null;
                if (exceptionInit) { exceptionReceiver = values[0]; values = values.Skip(1).ToArray(); }
                if (intrinsic.Special is "exception_new" or "exception_new_init")
                {
                    args = ["ptr %ctx", "i32 " + intrinsic.ExceptionKind, "ptr " + (values.Length > 0 ? values[0] : "null"), "ptr " + (values.Length > 1 ? values[1] : "null"), "ptr null", "i32 " + (values.Length == 0 ? 1 : 0)];
                }
                if (intrinsic.Special is "exception_param" or "exception_param_init")
                {
                    string parameter = intrinsic.ExceptionKind == 6 ? values[1] : values[0];
                    string message = intrinsic.ExceptionKind == 6 ? values[0] : values.Length > 1 ? values[1] : "null";
                    args = ["ptr %ctx", "i32 " + intrinsic.ExceptionKind, "ptr " + message, "ptr " + (values.Length > 2 ? values[2] : "null"), "ptr " + parameter, "i32 " + (values.Length == 1 || intrinsic.ExceptionKind == 6 ? 1 : 0)];
                }
                if (exceptionInit) args.Insert(1,"ptr " + exceptionReceiver);
                if (intrinsic.Special == "initialize")
                {
                    args[2] = "ptr " + values[1]; args.Add("i32 " + blobs[dataHandle!.Token].Bytes.Length);
                }
                if (intrinsic.Special == "substring1")
                {
                    string length = ReadLength(values[0], false), count = Fresh();
                    Line($"{count} = sub i32 {length}, {values[1]}"); args.Add("i32 " + count);
                }
                if (intrinsic.Special == "tochars0")
                {
                    string length = ReadLength(values[0], false);
                    args.Add("i32 0"); args.Add("i32 " + length);
                }
                string result;
                if(EmitNativeIntegerIntrinsic(intrinsic,values,Line,Fresh,RefAddress,label=>output.AppendLine(label+":"),kind=>flow!.Failure(ins.Offset,kind)) is {} nativeResult) result=nativeResult;
                else if (EmitNumericIntrinsic(intrinsic, values, Line, Fresh, label => output.AppendLine(label+":"),kind => flow!.Failure(ins.Offset,kind)) is { } numericResult) result=numericResult;
                else if (EmitGcIntrinsic(intrinsic, Line, Fresh, label => output.AppendLine(label+":"),kind => flow!.Failure(ins.Offset,kind)) is { } gcResult) result=gcResult;
                else if (intrinsic.Special=="array_convert") {
                    var fromType=intrinsic.Arguments[0];var target=intrinsic.Result;result=values[0];
                    if(fromType.Llvm!=target.Llvm) {
                        result=Fresh();
                        string operation=fromType.IsFloat ? "fpext" : target.IsFloat ? (UnsignedArrayNumber(fromType)?"uitofp":"sitofp") : UnsignedArrayNumber(fromType)?"zext":"sext";
                        Line($"{result} = {operation} {fromType.Llvm} {values[0]} to {target.Llvm}");
                    }
                }
                else if (intrinsic.Special=="nullable_compare") {
                    var type=intrinsic.Arguments[0];string less=Fresh(),greater=Fresh();
                    bool unsigned=type.Kind is TypeKind.NativeUInt or TypeKind.UInt64 or TypeKind.UInt32 or TypeKind.UInt16 or TypeKind.Byte or TypeKind.Char or TypeKind.Boolean;
                    Line($"{less} = {(type.IsFloat?"fcmp olt":unsigned?"icmp ult":"icmp slt")} {type.Llvm} {values[0]}, {values[1]}");
                    Line($"{greater} = {(type.IsFloat?"fcmp ogt":unsigned?"icmp ugt":"icmp sgt")} {type.Llvm} {values[0]}, {values[1]}");
                    if(type.IsFloat) {
                        string aNan=Fresh(),bNan=Fresh(),aOnly=Fresh(),bOnly=Fresh(),notA=Fresh(),notB=Fresh(),nanLess=Fresh(),nanGreater=Fresh();
                        Line($"{aNan} = fcmp uno {type.Llvm} {values[0]}, {values[0]}");Line($"{bNan} = fcmp uno {type.Llvm} {values[1]}, {values[1]}");
                        Line($"{notA} = xor i1 {aNan}, true");Line($"{notB} = xor i1 {bNan}, true");
                        Line($"{aOnly} = and i1 {aNan}, {notB}");Line($"{bOnly} = and i1 {bNan}, {notA}");
                        Line($"{nanLess} = or i1 {less}, {aOnly}");Line($"{nanGreater} = or i1 {greater}, {bOnly}");less=nanLess;greater=nanGreater;
                    }
                    string positive=Fresh();result=Fresh();Line($"{positive} = select i1 {greater}, i32 1, i32 0");Line($"{result} = select i1 {less}, i32 -1, i32 {positive}");
                }
                else if(intrinsic.Special=="type_metadata_identity")result=values[0];
                else if(intrinsic.Special=="type_metadata_wrap"){
                    result=Fresh();Line($"{result} = insertvalue {intrinsic.Result.Llvm} zeroinitializer,ptr {values[0]},0");
                }
                else if(intrinsic.Special=="type_metadata_unwrap"){
                    result=Fresh();Line($"{result} = extractvalue {intrinsic.Arguments[0].Llvm} {values[0]},0");
                }
                else if(intrinsic.Special=="enum_from_bits"){
                    result=values[0];
                    int width=intrinsic.Result.Kind is TypeKind.Byte or TypeKind.SByte?8:intrinsic.Result.Kind is TypeKind.Int16 or TypeKind.UInt16?16:intrinsic.Result.Bits;
                    if(width<32){
                        string narrow=Fresh();Line($"{narrow} = trunc i64 {values[0]} to i{width}");result=Fresh();
                        Line($"{result} = {(intrinsic.Result.Kind is TypeKind.SByte or TypeKind.Int16?"sext":"zext")} i{width} {narrow} to i32");
                    } else if(width==32){result=Fresh();Line($"{result} = trunc i64 {values[0]} to i32");}
                }
                else if (intrinsic.Special=="enum_bits") {
                    result=values[0]; if(intrinsic.Arguments[0].Bits!=64) {result=Fresh();Line($"{result} = zext i32 {values[0]} to i64");}
                }
                else if (intrinsic.Special=="enum_constant") result=intrinsic.ExceptionKind.ToString(System.Globalization.CultureInfo.InvariantCulture);
                else if (intrinsic.Special is "type_implements_true" or "type_implements_false") result = intrinsic.Special == "type_implements_true" ? "1" : "0";
                else if(intrinsic.Special=="ref_cas") {
                    string address=RefAddress(values[0]), equal=Fresh(), replacement=Fresh(); CheckNotNull(address); result=Fresh();
                    Line($"{result} = load ptr, ptr {address}, align {pointerAlign}");
                    Line($"{equal} = icmp eq ptr {result}, {values[2]}");
                    Line($"{replacement} = select i1 {equal}, ptr {values[1]}, ptr {result}");
                    Line($"store ptr {replacement}, ptr {address}, align {pointerAlign}");
                }
                else if (intrinsic.Runtime == "ha_sequence_length") result = ReadLength(values[0], false);
                else if (intrinsic.Runtime == "ha_string_char")
                {
                    string address = ElementAddress(values[0], values[1], "i16", false), unit = Fresh(); result = Fresh();
                    Line($"{unit} = load i16, ptr {address}, align 2"); Line($"{result} = zext i16 {unit} to i32");
                }
                else { result = Fresh(); Line($"{(intrinsic.Result == CliType.Void && intrinsic.Special != "initialize" ? "" : result + " = ")}call {(intrinsic.Special == "initialize" ? "i32" : intrinsic.Result.Llvm)} @{intrinsic.Runtime}({string.Join(", ", args)})"); }
                CheckPending();
                foreach(int root in constrainedRoots)Line($"store ptr null, ptr %callroot{root}");
                if(intrinsic.Special=="constrained_box")Line("store ptr null, ptr %newroot");
                if (intrinsic.Special == "initialize")
                {
                    string ok = Fresh(), label = "initialized" + temp++;
                    Line($"{ok} = icmp eq i32 {result}, 0"); Line($"br i1 {ok}, label %{label}, label %{flow!.Failure(ins.Offset, 12)}"); output.AppendLine(label + ":");
                }
                else if (intrinsic.Result.IsReference) { if (!intrinsic.NullableResult) CheckNotNull(result, 0, intrinsic.Runtime.StartsWith("ha_string_") ? 2 : 0); } else if (intrinsic.Result != CliType.Void && intrinsic.Special!="callback_invoke" && intrinsic.Special!="string_algorithm" && intrinsic.Special!="object_equality" && !intrinsic.Special.StartsWith("native_") && !intrinsic.Special.StartsWith("gc_") && !intrinsic.Special.StartsWith("numeric_") && !intrinsic.Special.StartsWith("enum_") && !intrinsic.Special.StartsWith("nullable_") && !intrinsic.Special.StartsWith("type_metadata_") && intrinsic.Special!="array_convert" && intrinsic.Special!="array_shape" && !intrinsic.Special.StartsWith("constrained_") && !intrinsic.Runtime.StartsWith("ha_math_") && intrinsic.Runtime is not ("ha_sequence_length" or "ha_string_char")) CheckNonnegative(result);
                if (intrinsic.Special == "invert") { string inverted = Fresh(); Line($"{inverted} = xor i32 {result}, 1"); result = inverted; }
                // The ABI string helper creates a fresh char array with a
                // private native descriptor. Publish its canonical AOT identity
                // before exposing it to casts, covariance or Array.Copy.
                if(intrinsic.Runtime=="ha_string_to_array") Line($"store ptr {TypeInfo(intrinsic.Result)}, ptr {result}, align {pointerAlign}");
                if (intrinsic.Result != CliType.Void) Push(intrinsic.Result, result);
            }
            else if (n == "newobj")
            {
                var ctor = Target(ins);
                if (ctor.Arguments[0].IsByRef) {
                    var valueType = ctor.Arguments[0].Element!;
                    string address = "%newstruct" + ins.Offset; Line($"store {valueType.Llvm} zeroinitializer, ptr {address}");
                    var args = new string[ctor.Arguments.Length]; args[0] = ByRef(address,"null");
                    for (int j=args.Length-1;j>0;--j) args[j] = Pop().Value;
                    Call(ctor,args); string loaded = Fresh(); Line($"{loaded} = load {valueType.Llvm}, ptr {address}"); Push(valueType,loaded);
                    Line($"br label %il{ins.Next}"); continue;
                }
                var layout = Layout(ctor.Arguments[0]);
                string instance = Fresh();
                // Arguments remain rooted across allocation; the new object is rooted
                // separately before consuming arguments and invoking its constructor.
                Line($"{instance} = call ptr @ha_alloc(ptr %ctx, ptr @{layout.Symbol}_info)");
                CheckNotNull(instance, 0); Store("newroot", ctor.Arguments[0], instance);
                if (Accepts(CliType.Exception,ctor.Arguments[0])) { string message=ExceptionTypeMessage(ctor.Arguments[0]); Line($"call void @ha_exception_set_type_message(ptr {instance}, ptr @{literals[message]}, i32 {message.Length})"); }
                var values = new string[ctor.Arguments.Length]; values[0] = instance;
                for (int j = values.Length - 1; j > 0; --j) values[j] = Pop().Value;
                Call(ctor, values); Push(ctor.Arguments[0], instance); Store("newroot", ctor.Arguments[0], "null");
            }
            else if (n is "call" or "callvirt")
            {
                if (IsObjectConstructor(ins)) Pop();
                else
                {
                    var target = Target(ins); var values = new string[target.Arguments.Length];
                    for (int j = values.Length - 1; j >= 0; --j) values[j] = Pop().Value;
                    if(ConstrainedReceiver(m,ins) is {IsReference:true}) {
                        string address=RefAddress(values[0]),receiver=Fresh();Line($"{receiver} = load ptr,ptr {address},align {pointerAlign}");values[0]=receiver;
                    }
                    if (n == "callvirt") CheckNotNull(target.Arguments[0].IsByRef ? RefAddress(values[0]) : values[0]);
                    string result = Call(target, values);
                    if (target.Signature.ReturnType != CliType.Void) Push(target.Signature.ReturnType, result);
                }
            }
            else if (n=="box")
            {
                var type=TokenType(ins);
                if (NullableElement(type) is { } nullableElement) {
                    // The helper allocates. Keep the operand in its registered
                    // evaluation-stack slot until the box exists, then pop it.
                    int operandIndex = stack.Count - 1; var operand = stack[operandIndex];
                    string kept = Load($"aggregate{operandIndex}_{operand.Symbol}", operand), result = Fresh();
                    Line($"{result} = call ptr @ha_nullable_box_{type.Symbol}(ptr %ctx, {type.Llvm} {kept})"); CheckPending();
                    Pop(); Push(new(TypeKind.Boxed, Element:nullableElement), result);
                }
                else if (type.IsReference) { var value=Pop(); Push(type,value.Value); }
                else {
                    string instance=Fresh(),address=Fresh();
                    Line($"{instance} = call ptr @ha_alloc(ptr %ctx, ptr @{BoxSymbol(type)}_info)"); CheckNotNull(instance,0);
                    var value=Pop(); Line($"{address} = getelementptr %{BoxSymbol(type)}, ptr {instance}, i32 0, i32 1");
                    Line($"store {type.Llvm} {value.Value}, ptr {address}, align {pointerAlign}"); Push(new(TypeKind.Boxed,Element:type),instance);
                }
            }
            else if ((n is "unbox" or "unbox.any") && !TokenType(ins).IsReference)
            {
                var instance=Pop(); var type=TokenType(ins); string address=Fresh();
                if (NullableElement(type) != null) {
                    if (n == "unbox") throw new CompilationException("Managed references into nullable boxes are unsupported; use unbox.any");
                    Line($"{address} = call {type.Llvm} @ha_nullable_unbox_{type.Symbol}(ptr %ctx, ptr {instance.Value})"); CheckPending(); Push(type,address);
                } else {
                Line($"{address} = call ptr @{UnboxFunction(type)}(ptr %ctx, ptr {instance.Value}, ptr {TypeInfo(type)})"); CheckPending();
                if (n=="unbox") Push(new(TypeKind.ByRef,Element:type),ByRef(address,instance.Value));
                else { string value=Fresh(); Line($"{value} = load {type.Llvm}, ptr {address}, align {pointerAlign}"); Push(type,value); }
                }
            }
            else if (n is "isinst" or "castclass" or "unbox.any")
            {
                var value = Pop(); var type = TokenType(ins); string match = Fresh(), ok = Fresh();
                if (type == CliType.Object) { Line($"{ok} = icmp ne ptr {value.Value}, null"); }
                else {
                    if (InterfaceTest(type)) { interfaceTests.Add(type); Line($"{match} = call i32 @{InterfaceTestSymbol(type)}(ptr {value.Value})"); }
                    else Line($"{match} = call i32 @ha_object_is(ptr {value.Value}, ptr {TypeInfo(NullableElement(type) ?? type)})");
                    Line($"{ok} = icmp ne i32 {match}, 0");
                }
                if (n == "isinst") { string result = Fresh(); Line($"{result} = select i1 {ok}, ptr {value.Value}, ptr null"); Push(type.IsReference ? type : new(TypeKind.Boxed,Element:type),result); }
                else {
                    string isNull = Fresh(), valid = Fresh(), label = "cast_ok" + temp++;
                    Line($"{isNull} = icmp eq ptr {value.Value}, null"); Line($"{valid} = or i1 {ok}, {isNull}");
                    Line($"br i1 {valid}, label %{label}, label %{flow!.Failure(ins.Offset,17)}"); output.AppendLine(label + ":"); Push(type.IsReference ? type : new(TypeKind.Boxed,Element:type),value.Value);
                }
            }
            else if (n == "endfilter") { var value=Pop(); Line("call i32 @ha_roots_pop(ptr %ctx, ptr %rootframe)"); Line($"ret i32 {value.Value}"); terminated=true; }
            else if (n is "throw" or "rethrow")
            {
                string exception;
                if (n == "throw") exception = Pop().Value;
                else { exception = Fresh(); Line($"{exception} = load ptr, ptr %ehslot{exceptionModel.CatchAt(ins.Offset)!.Id}"); }
                Line($"call void @{(stackTraceEnabled && n=="rethrow"?"ha_exception_restore":"ha_exception_throw")}(ptr %ctx, ptr {exception})"); Line($"br label %{flow!.Exceptional(ins.Offset)}"); terminated = true;
            }
            else if (n is "leave" or "leave.s") { Line($"br label %{flow!.Leave(ins.Offset, ins.Operand)}"); terminated = true; }
            else if (n == "endfinally") { flow!.EndFinally(ins.Offset); terminated = true; }
            else if (n == "ret")
            {
                string value = m.Signature.ReturnType == CliType.Void ? "" : Pop().Value;
                if (registerRoots) Line("call i32 @ha_roots_pop(ptr %ctx, ptr %rootframe)");
                Line(m.Signature.ReturnType == CliType.Void ? "ret void" : $"ret {m.Signature.ReturnType.Llvm} {value}"); terminated = true;
            }
            else if (ins.Op.FlowControl == System.Reflection.Emit.FlowControl.Branch) { Line($"br label %il{ins.Operand}"); terminated = true; }
            else if (n == "switch") {
                var index = Pop();
                output.AppendLine($"  switch i32 {index.Value}, label %il{ins.Next} [");
                for (int i=0;i<ins.Targets!.Length;i++) output.AppendLine($"    i32 {i}, label %il{ins.Targets[i]}");
                output.AppendLine("  ]"); terminated=true;
            }
            else if (ins.Op.FlowControl == System.Reflection.Emit.FlowControl.Cond_Branch)
            {
                string predicate, left, right, type;
                if (n.StartsWith("brtrue") || n.StartsWith("brfalse"))
                {
                    var v = Pop(); left = v.Value; right = v.Type.IsReference ? "null" : "0"; type = v.Type.Llvm; predicate = n.StartsWith("brtrue") ? "ne" : "eq";
                }
                else
                {
                    var rhs = Pop(); var lhs = Pop(); right = rhs.Value; left = lhs.Value; type = lhs.Type.Llvm;
                    string basis = n.EndsWith(".s") ? n[..^2] : n;
                    predicate = basis switch { "beq" => "eq", "bne.un" => "ne", "bge" => "sge", "bge.un" => "uge", "bgt" => "sgt", "bgt.un" => "ugt", "ble" => "sle", "ble.un" => "ule", "blt" => "slt", _ => "ult" };
                }
                string condition = Fresh(); Line($"{condition} = {(type is "float" or "double" ? "fcmp " + FloatPredicate(predicate) : "icmp " + predicate)} {type} {left}, {right}");
                Line($"br i1 {condition}, label %il{ins.Operand}, label %il{ins.Next}"); terminated = true;
            }
            if (!terminated) Line($"br label %il{ins.Next}");
        }
        if (objects) { flow!.Finish(); output.AppendLine("fault:\n  call void @llvm.trap()\n  unreachable"); }
        output.AppendLine("}\n");
        void Declare(string slot, string name, CliType type, int argument,int rootIndex)
        {
            int variableScope=slot.StartsWith("l") && int.TryParse(slot[1..],out int localIndex) ? localDebugScopes.GetValueOrDefault(localIndex,subprogram) : subprogram;
            int variable = AddDebug($"!DILocalVariable(name: \"{Escape(name)}\", {(argument > 0 ? $"arg: {argument}, " : "")}scope: !{variableScope}, file: !{file}, line: {firstLine}, type: {DebugType(type)})");
            // O0 backends do not consistently retain dbg.declare on a GEP temporary.
            // Describe the root-frame alloca plus a constant offset directly.
            string address=objects && type.IsReference && outlinedFilter==null ? "%roots" : "%"+slot;
            string expression=address=="%roots" ? $"DW_OP_plus_uconst, {rootIndex*(pointerBits/8)}" : "";
            int declarationLoc=AddDebug($"!DILocation(line: {firstLine}, column: 1, scope: !{variableScope})");
            output.AppendLine($"  call void @llvm.dbg.declare(metadata ptr {address}, metadata !{variable}, metadata !DIExpression({expression})), !dbg !{declarationLoc}");
        }
    }

    private int FileDebug(string path)
    {
        if (files.TryGetValue(path, out int value)) return value;
        value = AddDebug($"!DIFile(filename: \"{Escape(Path.GetFileName(path))}\", directory: \"{Escape(Path.GetDirectoryName(path) ?? "")}\")"); files.Add(path, value); return value;
    }
    private int AddDebug(string value) { debug.Add(value); return debug.Count - 1; }
    private static string Escape(string value) => value.Replace("\\", "\\5C").Replace("\"", "\\22").Replace("\n", "\\0A").Replace("\r", "\\0D");
}
