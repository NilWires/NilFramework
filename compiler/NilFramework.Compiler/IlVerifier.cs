using System.Reflection.Emit;

namespace NilFramework.Compiler;

// Stack types are explicit at each IL boundary. This is the first typed body
// representation; source IL operations remain intact until LLVM lowering.
internal sealed class IlVerifier(AotCompiler compiler, MethodModel method, ExceptionModel exceptions)
{
    private readonly HashSet<int> stackLocals=[];
    private readonly HashSet<int> stackArguments=[];
    private readonly HashSet<int> readOnlyLocals=[];
    private readonly HashSet<int> semanticReadOnlyLocals=[];
    private bool provenanceChanged;
    public VerifiedBody Verify()
    {
        VerifiedBody body;
        do { provenanceChanged=false; body=VerifyCore(); } while (provenanceChanged);
        return body;
    }
    private VerifiedBody VerifyCore()
    {
        if (method.Instructions.Count == 0) throw new CompilationException("Empty method body");
        var instructions = method.Instructions.ToDictionary(i => i.Offset);
        foreach (var ins in method.Instructions)
        {
            Validate(ins);
            exceptions.ValidateControl(ins);
            if (ins.Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch)
                foreach (int target in ins.BranchTargets) {
                    if (!instructions.ContainsKey(target)) throw Error(ins, "Invalid branch target");
                    exceptions.ValidateControl(ins, target, ins.Op == OpCodes.Leave || ins.Op == OpCodes.Leave_S);
                }
        }
        var inputs = new Dictionary<int, CliType[]>();
        var pending = new Queue<(int Offset, CliType[] Stack)>();
        pending.Enqueue((0, []));
        foreach (var handler in exceptions.Handlers) { pending.Enqueue((handler.Start, handler.CatchType is { } type ? [type] : [])); if (handler.Filter) pending.Enqueue((handler.Region.FilterOffset,[CliType.Exception])); }
        while (pending.TryDequeue(out var next))
        {
            if (!instructions.TryGetValue(next.Offset, out var ins)) throw new CompilationException("Control flow falls outside method");
            var stack = next.Stack;
            if (inputs.TryGetValue(next.Offset, out var previous))
            {
                if (stack.Length != previous.Length) throw Error(ins, "Stack height mismatch");
                stack = previous.Zip(stack, (a, b) => Merge(ins, a, b)).ToArray();
                if (stack.SequenceEqual(previous)) continue;
            }
            inputs[next.Offset] = stack;
            var result = Transfer(ins, stack);
            if (ins.Op == OpCodes.Ret || ins.Op == OpCodes.Throw || ins.Op == OpCodes.Rethrow || ins.Op == OpCodes.Endfinally || ins.Op == OpCodes.Endfilter) continue;
            if (ins.Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch) foreach (int target in ins.BranchTargets) pending.Enqueue((target, result));
            if (ins.Op.FlowControl != FlowControl.Branch) { exceptions.ValidateFallthrough(ins, ins.Next); pending.Enqueue((ins.Next, result)); }
        }
        return new(inputs);
    }

    private void Validate(Instruction i)
    {
        string n = i.Op.Name!;
        if(compiler.Objects && compiler.NativeIntegerConstant(i)!=null)return;
        if(compiler.Objects && n is "constrained." or "readonly.")return;
        if (compiler.Objects && n is "ldarga" or "ldarga.s" or "ldloca" or "ldloca.s" or "ldind.i" or "stind.i" or "ldind.i4" or "ldind.i8" or "ldind.r4" or "ldind.r8" or "ldind.i1" or "ldind.i2" or "ldind.u4" or "ldind.u1" or "ldind.u2" or "ldind.ref" or "stind.i4" or "stind.i8" or "stind.r4" or "stind.r8" or "stind.i1" or "stind.i2" or "stind.ref" or "ldobj" or "stobj" or "initobj" or "ldelema") return;
        if (AotCompiler.LoadArg(n)) { Index(i, "ldarg", method.Arguments.Length); return; }
        if (AotCompiler.LoadLocal(n)) { Index(i, "ldloc", method.Locals.Length); return; }
        if (AotCompiler.StoreLocal(n)) { Index(i, "stloc", method.Locals.Length); return; }
        if (AotCompiler.StoreArg(n)) { Index(i, "starg", method.Arguments.Length); return; }
        if (n == "ldnull" && !compiler.Objects) throw Error(i, "References require experimental objects");
        if (compiler.Objects && n is "throw" or "rethrow" or "endfilter" or "endfinally" or "leave" or "leave.s" or "add.ovf" or "add.ovf.un" or "sub.ovf" or "sub.ovf.un" or "mul.ovf" or "mul.ovf.un") return;
        if (compiler.Objects && n is "ldftn" or "ldvirtftn") { compiler.Target(i); return; }
        if (compiler.Objects && AotCompiler.NumericInstruction(n)) { if (n.StartsWith("conv.")) compiler.Conversion(n); return; }
        if (n == "switch" || compiler.Objects && n is "ldc.i8" or "ldc.r4" or "ldc.r8") return;
        if (n is "nop" or "ldnull" or "neg" or "not" or "conv.i4" or "conv.u4" or "conv.u1" or "conv.u2" or "dup" or "pop" or "ret" or "br" or "br.s" || n.StartsWith("ldc.i4") || AotCompiler.Binary(n)) return;
        if (compiler.Objects && (n is "newarr" or "ldlen" or "ldstr" || n is "ldelem.i" or "stelem.i" or "ldelem.i8" or "ldelem.r4" or "ldelem.r8" or "ldelem.i1" or "ldelem.i2" or "ldelem.i4" or "ldelem.u4" or "ldelem.u1" or "ldelem.u2" or "ldelem.ref" or "ldelem" or "stelem.i8" or "stelem.r4" or "stelem.r8" or "stelem.i4" or "stelem.i1" or "stelem.i2" or "stelem.ref" or "stelem")) return;
        if (compiler.Objects && n is "box" or "unbox" or "unbox.any") { compiler.TokenType(i); return; }
        if (compiler.Objects && n is "isinst" or "castclass") { compiler.TokenType(i); return; }
        if (n == "ldsfld" && compiler.IsStringEmpty(i)) return;
        if (n is "ldsfld" or "stsfld" or "ldsflda") { compiler.StaticField(i); return; }
        if (n == "ldtoken") { compiler.DataToken(i); return; }
        if (n is "call" or "callvirt" or "newobj")
        {
            if (compiler.Intrinsic(i) is { } intrinsic)
            {
                if ((n == "newobj") != intrinsic.Constructor || (n == "callvirt" && !intrinsic.Receiver)) throw Error(i, "Invalid string intrinsic invocation");
                return;
            }
            if (compiler.IsObjectConstructor(i))
            {
                if (n != "call") throw Error(i, "System.Object constructor is an intrinsic call only");
                return;
            }
            var target = compiler.Target(i);
            if (n == "newobj" && (!compiler.Objects || !target.IsConstructor || target.IsStatic || target.Signature.ReturnType != CliType.Void)) throw Error(i, "Unsupported newobj target");
            if (n == "callvirt" && target.IsStatic) throw Error(i, "callvirt requires an instance");
            return;
        }
        if (n is "ldfld" or "stfld" or "ldflda") { compiler.Field(i); return; }
        string branch = n.EndsWith(".s") ? n[..^2] : n;
        if (new[] { "brtrue", "brfalse", "beq", "bne.un", "bge", "bge.un", "bgt", "bgt.un", "ble", "ble.un", "blt", "blt.un" }.Contains(branch)) return;
        throw Error(i, $"Unsupported opcode '{n}'");
    }

    private CliType[] Transfer(Instruction ins, CliType[] input)
    {
        string n = ins.Op.Name!;
        var stack = input.ToList();
        CliType Pop()
        {
            if (stack.Count == 0) throw Error(ins, "Stack underflow");
            var value = stack[^1]; stack.RemoveAt(stack.Count - 1); return value;
        }
        void Expect(CliType expected)
        {
            if (!compiler.Accepts(expected,Pop())) throw Error(ins, "Stack type mismatch");
        }
        void Push(CliType t) => stack.Add(t.StackType);
        void ArrayIndex(){var type=Pop();if(type!=CliType.Int32 && !type.IsNativeInteger)throw Error(ins,"Array index/length requires Int32 or native integer");}
        void Compare(bool referenceEquality)
        {
            var right = Pop(); var left = Pop();
            if (left == right && (left.IsInteger || left.IsFloat)) return;
            if (referenceEquality && left.IsReference && right.IsReference) return;
            throw Error(ins, "Incompatible comparison types");
        }
        if(compiler.Objects && compiler.NativeIntegerConstant(ins) is {} nativeConstant){Push(nativeConstant.Type);return stack.ToArray();}
        if (n.StartsWith("ldarga") || n.StartsWith("ldloca"))
        {
            bool arg = n.StartsWith("ldarga"); int i = AotCompiler.VariableIndex(ins,arg ? "ldarga" : "ldloca");
            var slots = arg ? method.Arguments : method.Locals;
            if (i < 0 || i >= slots.Length || slots[i].IsByRef) throw Error(ins,"Invalid byref source slot");
            Push(new(TypeKind.ByRef,Element:slots[i],Token:-1));
        }
        else if (n.StartsWith("ldind") || n.StartsWith("stind") || n is "ldobj" or "stobj" or "initobj")
        {
            bool store = n.StartsWith("st") || n == "initobj";
            CliType? value = store && n != "initobj" ? Pop() : null;
            var pointer = Pop(); if (!pointer.IsByRef) throw Error(ins,"Indirect operation requires managed byref");
            if(store && pointer.ReadOnly)throw Error(ins,"Cannot write through a readonly managed reference");
            var element = pointer.Element!;
            if (n is "ldobj" or "stobj" or "initobj") { if (compiler.TokenType(ins) != element) throw Error(ins,"Indirect token mismatch"); }
            else {
                bool valid = n.EndsWith("r4") ? element==CliType.Single : n.EndsWith("r8") ? element==CliType.Double : n.EndsWith("i8") ? element.Kind is TypeKind.Int64 or TypeKind.UInt64 : n is "ldind.i" or "stind.i" ? element.IsNativeInteger : n.EndsWith("ref") ? element.IsReference : (n.EndsWith("i4") || n.EndsWith("u4")) ? element.Kind is TypeKind.Int32 or TypeKind.UInt32 : n.EndsWith("i1") || n.EndsWith("u1") ? element.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean : element.Kind is TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16;
                if (!valid) throw Error(ins,"Indirect opcode/type mismatch");
            }
            if (value != null && !compiler.Accepts(element,value)) throw Error(ins,"Indirect store type mismatch");
            if (!store) Push(element);
        }
        else if (n == "ldelema") {
            ArrayIndex(); var array = Pop(); var element = AotCompiler.ArrayElement(array,ins);
            if (compiler.TokenType(ins) != element) throw Error(ins,"ldelema token mismatch");
            bool controlled=compiler.ReadOnlyArrayAddress(method,ins);Push(new(TypeKind.ByRef,Element:element,ReadOnly:controlled,Controlled:controlled));
        }
        else if (n is "ldftn" or "ldvirtftn") {
            var target=compiler.Target(ins);
            if(n=="ldvirtftn"){
                if(target.IsStatic)throw Error(ins,"ldvirtftn requires an instance method");
                Expect(compiler.DelegateReceiver(target));
            }
            Push(new(TypeKind.MethodHandle,Token:System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(target.Identity)));
        }
        else if (n == "ldc.i8") Push(CliType.Int64);
        else if (n is "ldc.r4" or "ldc.r8") Push(n=="ldc.r4" ? CliType.Single : CliType.Double);
        else if (n == "switch") Expect(CliType.Int32);
        else if (AotCompiler.NumericInstruction(n)) {
            if (n.StartsWith("conv.")) {
                var type=Pop(); if (!type.IsInteger && !type.IsFloat) throw Error(ins,"Numeric conversion requires a number");
                Push(compiler.Conversion(n).Type);
            } else if(n is "neg" or "not" or "ckfinite") {
                var type=Pop();
                if (!type.IsInteger && !type.IsFloat || n=="not" && !type.IsInteger || n=="ckfinite" && !type.IsFloat) throw Error(ins,"Invalid numeric unary operand");
                Push(type);
            } else if(n.StartsWith('c')) {
                if (n == "cgt.un" && stack.Count>=2 && stack[^1].IsReference && stack[^2].IsReference && stack[^1].Kind!=TypeKind.Null && stack[^2].Kind!=TypeKind.Null) throw Error(ins,"Reference cgt.un requires a null operand");
                Compare(n is "ceq" or "cgt.un"); Push(CliType.Int32);
            } else {
                var right=Pop(); var left=Pop(); bool shift=n is "shl" or "shr" or "shr.un";
                if ((!left.IsInteger && !left.IsFloat) || (shift ? !left.IsInteger || right!=CliType.Int32 : left!=right) ||
                    left.IsFloat && (n is "and" or "or" or "xor" || n.Contains(".ovf") || n.EndsWith(".un"))) throw Error(ins,"Numeric operand type mismatch");
                Push(left);
            }
        }
        else if (n.StartsWith("ldc.i4")) Push(CliType.Int32);
        else if (n=="box") {
            var type=compiler.TokenType(ins); Expect(type);
            Push(type.IsReference ? type : new(TypeKind.Boxed,Element:compiler.NullableElement(type) ?? type));
        }
        else if (n is "unbox" or "unbox.any") {
            if (!Pop().IsReference) throw Error(ins,"Unbox requires object reference");
            var type=compiler.TokenType(ins);
            if (n=="unbox" && !AotCompiler.Boxable(type)) throw Error(ins,"unbox requires value type");
            Push(n=="unbox" ? new(TypeKind.ByRef,Element:type) : type);
        }
        else if (n == "isinst" || n == "castclass") { if (!Pop().IsReference) throw Error(ins,"Cast requires reference"); var type = compiler.TokenType(ins); if (!type.IsReference && !AotCompiler.Boxable(type)) throw Error(ins,"Unsupported cast target"); Push(type.IsReference ? type : new(TypeKind.Boxed,Element:type)); }
        else if (n == "endfilter") { Expect(CliType.Int32); if (stack.Count != 0) throw Error(ins,"Nonempty endfilter stack"); }
        else if (n == "throw") { Expect(CliType.Exception); stack.Clear(); } // ECMA-335: throw empties the evaluation stack.
        else if (n is "rethrow" or "endfinally") { if (stack.Count != 0) throw Error(ins, "Nonempty handler exit stack"); }
        else if (n is "leave" or "leave.s") stack.Clear();
        else if (n == "ldsfld" && !compiler.IsStringEmpty(ins)) Push(compiler.StaticField(ins).Type);
        else if (n == "ldsflda") Push(new(TypeKind.ByRef,Element:compiler.StaticField(ins).Type,ReadOnly:compiler.ReadOnlyStaticField(method,ins)));
        else if (n == "stsfld") {if(compiler.ReadOnlyStaticField(method,ins))throw Error(ins,"Cannot modify a readonly static field");Expect(compiler.StaticField(ins).Type);}
        else if (n == "ldstr" || n == "ldsfld") Push(CliType.String);
        else if (n == "ldtoken") Push(compiler.DataToken(ins));
        else if (n == "ldnull") Push(CliType.Null);
        else if (n == "newarr") { ArrayIndex(); Push(compiler.NewArrayType(ins)); }
        else if (n == "ldlen") { if (Pop().Kind is not (TypeKind.Array or TypeKind.ArrayBase or TypeKind.Null)) throw Error(ins, "ldlen requires array"); Push(CliType.Int32); }
        else if (n.StartsWith("ldelem") || n.StartsWith("stelem"))
        {
            bool store = n.StartsWith("stelem");
            CliType? value = store ? Pop() : null;
            ArrayIndex();
            var element = AotCompiler.ArrayElement(Pop(), ins);
            if (!AotCompiler.ElementOpcodeMatches(n, element) || (n is "ldelem" or "stelem" && compiler.TokenType(ins) != element)) throw Error(ins, "Array element opcode/type mismatch");
            if (store) { if (!compiler.Accepts(element,value!)) throw Error(ins, "Array store type mismatch"); }
            else Push(element);
        }
        else if (AotCompiler.LoadArg(n)) { int i=AotCompiler.VariableIndex(ins,"ldarg"); var type=method.Arguments[i]; Push(type.IsByRef && stackArguments.Contains(i) ? type with {Token=-1} : type); }
        else if (AotCompiler.LoadLocal(n)) { int i=AotCompiler.VariableIndex(ins,"ldloc"); var type=method.Locals[i];if(readOnlyLocals.Contains(i))type=type with {ReadOnly=true,Controlled=!semanticReadOnlyLocals.Contains(i)}; Push(type.IsByRef && stackLocals.Contains(i) ? type with {Token=-1} : type); }
        else if (AotCompiler.StoreLocal(n) || AotCompiler.StoreArg(n)) {
            bool local=AotCompiler.StoreLocal(n); int i=AotCompiler.VariableIndex(ins,local ? "stloc" : "starg");
            var expected=local ? method.Locals[i] : method.Arguments[i]; var actual=Pop();
            if(local && actual.IsByRef && actual.ReadOnly){expected=expected with {ReadOnly=true};if(readOnlyLocals.Add(i))provenanceChanged=true;if(!actual.Controlled && semanticReadOnlyLocals.Add(i))provenanceChanged=true;}
            if (!compiler.Accepts(expected,actual)) throw Error(ins,"Stack type mismatch");
            if (actual.IsByRef && actual.Token<0 && (local ? stackLocals : stackArguments).Add(i)) provenanceChanged=true;
        }
        else if (n == "dup") { var t = Pop(); Push(t); Push(t); }
        else if (n == "pop") Pop();
        else if (n is "ldfld" or "stfld" or "ldflda")
        {
            var field = compiler.Field(ins);
            if (n == "stfld") Expect(field.Type);
            var owner = Pop();
            if(n=="stfld" && (owner.ReadOnly || compiler.ReadOnlyField(method,field)))throw Error(ins,"Cannot modify a readonly field or receiver");
            if (!compiler.Accepts(field.Owner.Type,owner.IsByRef ? owner.Element! : owner)) throw Error(ins,"Field receiver type mismatch");
            if (n == "ldfld") Push(field.Type);
            if (n == "ldflda") Push(new(TypeKind.ByRef,Element:field.Type,Token:owner.IsByRef ? owner.Token : 0,ReadOnly:owner.ReadOnly || compiler.ReadOnlyField(method,field),Controlled:owner.Controlled && !compiler.ReadOnlyField(method,field)));
        }
        else if (n is "call" or "callvirt" or "newobj")
        {
            if (compiler.Intrinsic(ins) is { } intrinsic)
            {
                if(intrinsic.Special=="delegate_new" && (stack.Count<2 || !compiler.DelegateTargetCompatible(intrinsic.Result,stack[^1],stack[^2])))
                    throw Error(ins,"Delegate target has an incompatible managed signature");
                if (intrinsic.Special.StartsWith("arraycopy") && intrinsic.Runtime=="ha_array_copy") {
                    var args=stack.Skip(stack.Count-intrinsic.Arguments.Length).ToArray();
                    foreach (int index in intrinsic.Special=="arraycopy5" ? new[] {0,2} : new[] {0,1})
                        if (args.Length<=index || args[index].Kind!=TypeKind.Null && args[index]!=new CliType(TypeKind.Array,Element:CliType.Byte))
                            throw Error(ins,"Array.Copy/CopyTo currently requires statically typed byte arrays");
                }
                if(intrinsic.Runtime=="ha_managed_array_copy" && stack.Count>=intrinsic.Arguments.Length) {
                    var args=stack.Skip(stack.Count-intrinsic.Arguments.Length).ToArray();
                    compiler.RememberArrayCopySite(args[0],args[intrinsic.Special=="arraycopy5"?2:1]);
                }
                for (int i = intrinsic.Arguments.Length - 1; i >= 0; --i) {
                    var expected=intrinsic.Arguments[i];
                    if(i==0 && intrinsic.Special=="constrained_local" && stack.Count>0 && stack[^1].Controlled)expected=expected with {ReadOnly=true};
                    Expect(expected);
                }
                if (intrinsic.Result != CliType.Void) Push(intrinsic.Result);
            }
            else if (compiler.IsObjectConstructor(ins)) Expect(CliType.Object);
            else
            {
                var target = compiler.Target(ins);
                var parameters = n == "newobj" ? target.Arguments.Skip(1).ToArray() : target.Arguments;
                if(compiler.ConstrainedReceiver(method,ins) is { } constrained) {parameters=parameters.ToArray();parameters[0]=new(TypeKind.ByRef,Element:constrained,ReadOnly:constrained.IsReference || target.Arguments[0].ReadOnly || stack.Count>=parameters.Length && stack[stack.Count-parameters.Length].Controlled);}
                bool returnsStack=stack.Skip(stack.Count-parameters.Length).Any(t => t.IsByRef && t.Token<0);
                for (int i = parameters.Length - 1; i >= 0; --i) Expect(parameters[i]);
                if (n == "newobj") Push(target.Arguments[0].IsByRef ? target.Arguments[0].Element! : target.Arguments[0]);
                else if (target.Signature.ReturnType != CliType.Void) Push(target.Signature.ReturnType.IsByRef && returnsStack ? target.Signature.ReturnType with { Token=-1 } : target.Signature.ReturnType);
            }
        }
        else if (n == "ret")
        {
            if (method.Signature.ReturnType.IsByRef && stack.Count>0 && stack[^1].Token<0) throw Error(ins,"Byref return escapes method stack storage");
            if (method.Signature.ReturnType != CliType.Void) Expect(method.Signature.ReturnType);
            if (stack.Count != 0) throw Error(ins, "Nonempty stack at return");
        }
        else if (ins.Op.FlowControl == FlowControl.Cond_Branch)
        {
            if (n.StartsWith("brtrue") || n.StartsWith("brfalse"))
            {
                var t = Pop(); if (t != CliType.Int32 && t!=CliType.Int64 && !t.IsNativeInteger && !t.IsReference) throw Error(ins, "Invalid branch condition");
            }
            else Compare(n.StartsWith("beq") || n.StartsWith("bne.un"));
        }
        if (stack.Count > method.MaxStack) throw Error(ins, "MaxStack exceeded");
        return stack.ToArray();
    }

    private CliType Merge(Instruction ins, CliType a, CliType b)
    {
        if (a == b) return a;
        if (a.IsByRef && b.IsByRef && a.Element==b.Element) return a with {Token=Math.Min(a.Token,b.Token),ReadOnly=a.ReadOnly||b.ReadOnly,Controlled=(a.Controlled||!a.ReadOnly)&&(b.Controlled||!b.ReadOnly)};
        if (a.IsReference && b.IsReference)
        {
            if (a.Kind == TypeKind.Null) return b;
            if (b.Kind == TypeKind.Null) return a;
            return compiler.CommonType(a,b);
        }
        throw Error(ins, "Stack type mismatch at merge");
    }
    private static void Index(Instruction i, string prefix, int length)
    {
        int index = AotCompiler.VariableIndex(i, prefix);
        if (index < 0 || index >= length) throw Error(i, "Invalid variable index");
    }
    private static CompilationException Error(Instruction ins, string message) => new($"{message} at IL_{ins.Offset:x4} ({ins.Op.Name})");
}
