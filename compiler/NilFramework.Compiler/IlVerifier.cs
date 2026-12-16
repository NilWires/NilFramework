// The IL verifier. AotCompiler.CompileInvariant runs it once on every discovered method that has a body, after
// Discover has decoded the instructions and resolved the call targets. It does two things:
//   1. it refuses every instruction that is outside the supported profile or is used in an invalid way, so
//      that the emitter never meets IL it cannot lower;
//   2. it computes, by abstract interpretation of the evaluation stack, the type of every stack slot on entry
//      to every reachable instruction. The emitter (LlvmEmitter.cs) reads these types to pick the LLVM type
//      and the storage of each stack position.
// The verifier does not rewrite the IL and emits nothing.
using System.Reflection.Emit;

namespace NilFramework.Compiler;

// Stack types are explicit at each IL boundary. This is the first typed body
// representation; source IL operations remain intact until LLVM lowering.
/// <summary>Checks the body of one method and computes its evaluation-stack types.</summary>
/// <param name="compiler">
/// The compilation. The verifier asks it to resolve the metadata tokens of instructions (types, fields, call
/// targets, intrinsics) and to decide assignability between types.
/// </param>
/// <param name="method">The method to verify. Its instructions must be decoded and its calls resolved.</param>
/// <param name="exceptions">The try/catch/finally structure of the same method.</param>
internal sealed class IlVerifier(AotCompiler compiler, MethodModel method, ExceptionModel exceptions)
{
    // What the verifier has learned about the byref variables of the method. The declared type of a byref
    // local or argument does not say where a stored pointer points or whether it may be written through, so
    // these sets are filled from the stores (stloc, starg) seen during a pass and consulted at the loads.
    /// <summary>Indices of byref locals that have received a pointer into this method's stack storage.</summary>
    private readonly HashSet<int> stackLocals = [];

    /// <summary>Indices of byref arguments that have received such a pointer through starg.</summary>
    private readonly HashSet<int> stackArguments = [];

    /// <summary>Indices of byref locals that have received a read-only pointer.</summary>
    private readonly HashSet<int> readOnlyLocals = [];

    /// <summary>
    /// The read-only locals whose pointer is read-only by declaration (an in parameter, a readonly field) and
    /// not merely by a readonly. prefix; see <see cref="CliType.Controlled"/>.
    /// </summary>
    private readonly HashSet<int> semanticReadOnlyLocals = [];

    /// <summary>
    /// Set when one of the four sets grew during the current pass. A load that was interpreted before the
    /// store that grew the set got a type that is no longer right, so the pass has to be repeated.
    /// </summary>
    private bool provenanceChanged;

    /// <summary>
    /// Verifies the method and returns the stack types of its instructions.
    /// </summary>
    /// <exception cref="CompilationException">The body is invalid or uses an unsupported construct.</exception>
    public VerifiedBody Verify()
    {
        // Repeat the whole analysis until no pass adds to the sets above. The sets only grow and are bounded
        // by the number of variables, so this ends; the result of the last pass was computed with final sets.
        VerifiedBody body;
        do
        {
            provenanceChanged = false;
            body = VerifyCore();
        } while (provenanceChanged);
        return body;
    }

    /// <summary>One pass over the body: per-instruction checks, then the stack-type data flow.</summary>
    private VerifiedBody VerifyCore()
    {
        if (method.Instructions.Count == 0)
            throw new CompilationException("Empty method body");
        // Instructions by offset; a branch target is valid only when it is the start of an instruction.
        var instructions = method.Instructions.ToDictionary(instruction => instruction.Offset);
        // Part 1: checks that need no stack types. Every instruction is looked at, reachable or not: is the
        // opcode supported, does it stand where the exception structure allows it, and does each branch go to
        // an instruction without entering or leaving a protected region in a forbidden way.
        foreach (var instruction in method.Instructions)
        {
            Validate(instruction);
            exceptions.ValidateControl(instruction);
            if (instruction.Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch)
                foreach (int target in instruction.BranchTargets)
                {
                    if (!instructions.ContainsKey(target))
                        throw Error(instruction, "Invalid branch target");
                    exceptions.ValidateControl(
                        instruction,
                        target,
                        instruction.Op == OpCodes.Leave || instruction.Op == OpCodes.Leave_S
                    );
                }
        }
        // Part 2: a work-list data flow over the control-flow graph.
        // inputs: the stack types on entry to each instruction reached so far (the result of the pass).
        // pending: instructions to interpret, each with the stack an incoming edge delivers.
        var inputs = new Dictionary<int, CliType[]>();
        var pending = new Queue<(int Offset, CliType[] Stack)>();
        // Entry points. The method starts with an empty stack. A catch handler starts with the caught
        // exception on the stack, a finally or fault handler with an empty stack. A filter clause has two
        // entries, the filter expression and its handler, and both start with the exception object.
        pending.Enqueue((0, []));
        foreach (var handler in exceptions.Handlers)
        {
            pending.Enqueue((handler.Start, handler.CatchType is { } type ? [type] : []));
            if (handler.Filter)
                pending.Enqueue((handler.Region.FilterOffset, [CliType.Exception]));
        }
        while (pending.TryDequeue(out var next))
        {
            if (!instructions.TryGetValue(next.Offset, out var instruction))
                throw new CompilationException("Control flow falls outside method");
            var stack = next.Stack;
            // The instruction was reached before over another edge: both edges must deliver the same number
            // of slots, and each slot gets a type that covers both. When that changes nothing, everything
            // downstream is already computed for this input and the edge needs no further work.
            if (inputs.TryGetValue(next.Offset, out var previous))
            {
                if (stack.Length != previous.Length)
                    throw Error(instruction, "Stack height mismatch");
                stack = previous.Zip(stack, (recorded, incoming) => Merge(instruction, recorded, incoming)).ToArray();
                if (stack.SequenceEqual(previous))
                    continue;
            }
            inputs[next.Offset] = stack;
            var stackAfter = Transfer(instruction, stack);
            // These instructions have no successor inside the method body.
            if (
                instruction.Op == OpCodes.Ret
                || instruction.Op == OpCodes.Throw
                || instruction.Op == OpCodes.Rethrow
                || instruction.Op == OpCodes.Endfinally
                || instruction.Op == OpCodes.Endfilter
            )
                continue;
            // Successors: every branch target (all table entries of a switch), and the next instruction unless
            // the branch is unconditional (br, leave). Falling through may not cross a region boundary.
            if (instruction.Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch)
                foreach (int target in instruction.BranchTargets)
                    pending.Enqueue((target, stackAfter));
            if (instruction.Op.FlowControl != FlowControl.Branch)
            {
                exceptions.ValidateFallthrough(instruction, instruction.Next);
                pending.Enqueue((instruction.Next, stackAfter));
            }
        }
        return new(inputs);
    }

    /// <summary>
    /// Decides whether one instruction is supported at all, without looking at the stack. Returns for an
    /// accepted instruction and throws for any other. Where an instruction carries a metadata token, the token
    /// is resolved here (the result is discarded), so that a token the compiler cannot handle is reported for
    /// unreachable code as well.
    /// </summary>
    /// <remarks>
    /// Most groups are accepted only under <c>compiler.Objects</c>, the managed object profile. Without it the
    /// supported set is integer arithmetic, locals and arguments, branches and calls. The order of the tests
    /// matters in a few places: an earlier group returns before a later, more general test would see the name.
    /// </remarks>
    /// <param name="instruction">The instruction.</param>
    private void Validate(Instruction instruction)
    {
        // The opcode name as System.Reflection.Emit spells it: lower case with dots ("ldind.i4", "br.s").
        string name = instruction.Op.Name!;
        // sizeof of a scalar type and ldsfld of IntPtr.Zero or UIntPtr.Zero: the compiler folds them to
        // constants.
        if (compiler.Objects && compiler.NativeIntegerConstant(instruction) != null)
            return;
        // Prefixes. Discover has already checked that they stand directly before callvirt and ldelema.
        if (compiler.Objects && name is "constrained." or "readonly.")
            return;
        // Managed pointers: taking the address of an argument, local or array element, and loading, storing
        // or zero-initializing through a pointer.
        if (
            compiler.Objects
            && name
                is "ldarga"
                    or "ldarga.s"
                    or "ldloca"
                    or "ldloca.s"
                    or "ldind.i"
                    or "stind.i"
                    or "ldind.i4"
                    or "ldind.i8"
                    or "ldind.r4"
                    or "ldind.r8"
                    or "ldind.i1"
                    or "ldind.i2"
                    or "ldind.u4"
                    or "ldind.u1"
                    or "ldind.u2"
                    or "ldind.ref"
                    or "stind.i4"
                    or "stind.i8"
                    or "stind.r4"
                    or "stind.r8"
                    or "stind.i1"
                    or "stind.i2"
                    or "stind.ref"
                    or "ldobj"
                    or "stobj"
                    or "initobj"
                    or "ldelema"
        )
            return;
        // ldarg, ldloc, stloc, starg in all their forms: the variable index must exist.
        if (AotCompiler.LoadArg(name))
        {
            Index(instruction, "ldarg", method.Arguments.Length);
            return;
        }
        if (AotCompiler.LoadLocal(name))
        {
            Index(instruction, "ldloc", method.Locals.Length);
            return;
        }
        if (AotCompiler.StoreLocal(name))
        {
            Index(instruction, "stloc", method.Locals.Length);
            return;
        }
        if (AotCompiler.StoreArg(name))
        {
            Index(instruction, "starg", method.Arguments.Length);
            return;
        }
        if (name == "ldnull" && !compiler.Objects)
            throw Error(instruction, "References require experimental objects");
        // Exception handling and overflow-checked arithmetic, which raises OverflowException.
        if (
            compiler.Objects
            && name
                is "throw"
                    or "rethrow"
                    or "endfilter"
                    or "endfinally"
                    or "leave"
                    or "leave.s"
                    or "add.ovf"
                    or "add.ovf.un"
                    or "sub.ovf"
                    or "sub.ovf.un"
                    or "mul.ovf"
                    or "mul.ovf.un"
        )
            return;
        // Method pointers for delegate creation. Target throws when Discover recorded no target for them.
        if (compiler.Objects && name is "ldftn" or "ldvirtftn")
        {
            compiler.Target(instruction);
            return;
        }
        // The full numeric set of the object profile: binary operators and comparisons, div and rem, neg,
        // not, ckfinite, the .ovf forms and all conversions. Conversion throws for a conv. form it has no
        // target type for.
        if (compiler.Objects && AotCompiler.NumericInstruction(name))
        {
            if (name.StartsWith("conv."))
                compiler.Conversion(name);
            return;
        }
        // 64-bit and floating-point constants need the object profile; switch does not.
        if (name == "switch" || compiler.Objects && name is "ldc.i8" or "ldc.r4" or "ldc.r8")
            return;
        // The instructions that are accepted in both profiles: 32-bit integer arithmetic and a few stack and
        // control operations. (ldnull without the object profile was refused above.)
        if (
            name
                is "nop"
                    or "ldnull"
                    or "neg"
                    or "not"
                    or "conv.i4"
                    or "conv.u4"
                    or "conv.u1"
                    or "conv.u2"
                    or "dup"
                    or "pop"
                    or "ret"
                    or "br"
                    or "br.s"
            || name.StartsWith("ldc.i4")
            || AotCompiler.Binary(name)
        )
            return;
        // Arrays and string literals: creation, length, and element access for every element kind.
        if (
            compiler.Objects
            && (
                name is "newarr" or "ldlen" or "ldstr"
                || name
                    is "ldelem.i"
                        or "stelem.i"
                        or "ldelem.i8"
                        or "ldelem.r4"
                        or "ldelem.r8"
                        or "ldelem.i1"
                        or "ldelem.i2"
                        or "ldelem.i4"
                        or "ldelem.u4"
                        or "ldelem.u1"
                        or "ldelem.u2"
                        or "ldelem.ref"
                        or "ldelem"
                        or "stelem.i8"
                        or "stelem.r4"
                        or "stelem.r8"
                        or "stelem.i4"
                        or "stelem.i1"
                        or "stelem.i2"
                        or "stelem.ref"
                        or "stelem"
            )
        )
            return;
        // Boxing and casts: the type token must name a type the compiler can represent.
        if (compiler.Objects && name is "box" or "unbox" or "unbox.any")
        {
            compiler.TokenType(instruction);
            return;
        }
        if (compiler.Objects && name is "isinst" or "castclass")
        {
            compiler.TokenType(instruction);
            return;
        }
        // Static fields. string.Empty is not a field of the compiled assembly; it is loaded as a literal.
        // For every other static field StaticField resolves the field and throws when it cannot.
        if (name == "ldsfld" && compiler.IsStringEmpty(instruction))
            return;
        if (name is "ldsfld" or "stsfld" or "ldsflda")
        {
            compiler.StaticField(instruction);
            return;
        }
        // ldtoken of a type, or of a field that holds initial data (an array initializer).
        if (name == "ldtoken")
        {
            compiler.DataToken(instruction);
            return;
        }
        // Calls. There are three kinds of callee, tested in this order.
        if (name is "call" or "callvirt" or "newobj")
        {
            // 1. An intrinsic: a method the compiler implements itself, mostly by a call into the C runtime.
            // The instruction must match its form: newobj exactly for intrinsic constructors, and callvirt
            // only for intrinsics that take a receiver.
            if (compiler.Intrinsic(instruction) is { } intrinsic)
            {
                if ((name == "newobj") != intrinsic.Constructor || (name == "callvirt" && !intrinsic.Receiver))
                    throw Error(instruction, "Invalid string intrinsic invocation");
                return;
            }
            // 2. The System.Object constructor (and the System.EventArgs one when that class is not part of
            // the compiled assembly), which a derived constructor calls with `call`. The generated code for it
            // only takes the receiver off the stack.
            if (compiler.IsObjectConstructor(instruction))
            {
                if (name != "call")
                    throw Error(instruction, "System.Object constructor is an intrinsic call only");
                return;
            }
            // 3. A method of the compiled assembly, resolved by Discover. newobj needs an instance constructor
            // and callvirt an instance method.
            var target = compiler.Target(instruction);
            if (
                name == "newobj"
                && (
                    !compiler.Objects
                    || !target.IsConstructor
                    || target.IsStatic
                    || target.Signature.ReturnType != CliType.Void
                )
            )
                throw Error(instruction, "Unsupported newobj target");
            if (name == "callvirt" && target.IsStatic)
                throw Error(instruction, "callvirt requires an instance");
            return;
        }
        // Instance fields: Field resolves the field and lays out its owner, and throws for a static field.
        if (name is "ldfld" or "stfld" or "ldflda")
        {
            compiler.Field(instruction);
            return;
        }
        // Conditional branches, compared without the ".s" of the short form.
        string branch = name.EndsWith(".s") ? name[..^2] : name;
        if (
            new[]
            {
                "brtrue",
                "brfalse",
                "beq",
                "bne.un",
                "bge",
                "bge.un",
                "bgt",
                "bgt.un",
                "ble",
                "ble.un",
                "blt",
                "blt.un",
            }.Contains(branch)
        )
            return;
        throw Error(instruction, $"Unsupported opcode '{name}'");
    }

    /// <summary>
    /// The transfer function of the data flow: interprets one instruction on stack types instead of values.
    /// It takes the operand types the instruction consumes off the stack, checks them, and puts the result
    /// type on. Only instructions that <see cref="Validate"/> accepted arrive here.
    /// </summary>
    /// <param name="instruction">The instruction.</param>
    /// <param name="input">The stack types before the instruction, bottom first. Not modified.</param>
    /// <returns>The stack types after the instruction.</returns>
    /// <remarks>
    /// As a side effect, a store to a byref local or argument may add to the provenance sets of the class and
    /// set <see cref="provenanceChanged"/>, and a managed Array.Copy call is reported to the compiler.
    /// An instruction no branch below matches (nop, br) leaves the stack as it is.
    /// </remarks>
    private CliType[] Transfer(Instruction instruction, CliType[] input)
    {
        string name = instruction.Op.Name!;
        // The working copy of the stack; its last element is the stack top.
        var stack = input.ToList();
        // Takes the top type off the stack.
        CliType Pop()
        {
            if (stack.Count == 0)
                throw Error(instruction, "Stack underflow");
            var value = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            return value;
        }
        // Takes the top type off the stack and requires that a value of it may be used as `expected`.
        void Expect(CliType expected)
        {
            if (!compiler.Accepts(expected, Pop()))
                throw Error(instruction, "Stack type mismatch");
        }
        // Puts a type on the stack in its stack form: small integers widen to Int32, enums lose their identity.
        void Push(CliType type) => stack.Add(type.StackType);
        // Takes an array index or an array length off the stack.
        void ArrayIndex()
        {
            var type = Pop();
            if (type != CliType.Int32 && !type.IsNativeInteger)
                throw Error(instruction, "Array index/length requires Int32 or native integer");
        }
        // Takes the two operands of a comparison off the stack. Numbers must have the same stack type. Two
        // references may be compared only where referenceEquality is set, that is, by the instructions that
        // test identity (ceq, beq, bne.un, and cgt.un as a test against null).
        void Compare(bool referenceEquality)
        {
            var right = Pop();
            var left = Pop();
            if (left == right && (left.IsInteger || left.IsFloat))
                return;
            if (referenceEquality && left.IsReference && right.IsReference)
                return;
            throw Error(instruction, "Incompatible comparison types");
        }
        // sizeof and IntPtr.Zero / UIntPtr.Zero, folded to a constant of the reported type.
        if (compiler.Objects && compiler.NativeIntegerConstant(instruction) is { } nativeConstant)
        {
            Push(nativeConstant.Type);
            return stack.ToArray();
        }
        // ldarga, ldloca: the address of an argument or local. The variable may not itself be a byref (there
        // are no pointers to pointers). Token -1 records that the new pointer refers to this method's stack
        // storage; `ret` uses the mark to keep such a pointer from being returned.
        if (name.StartsWith("ldarga") || name.StartsWith("ldloca"))
        {
            bool isArgument = name.StartsWith("ldarga");
            int index = AotCompiler.VariableIndex(instruction, isArgument ? "ldarga" : "ldloca");
            var slots = isArgument ? method.Arguments : method.Locals;
            if (index < 0 || index >= slots.Length || slots[index].IsByRef)
                throw Error(instruction, "Invalid byref source slot");
            Push(new(TypeKind.ByRef, Element: slots[index], Token: -1));
        }
        // ldind.*, stind.*, ldobj, stobj, initobj: a load or store through a managed pointer. Stack, from
        // the bottom: the pointer, then for stind and stobj the value to store.
        else if (name.StartsWith("ldind") || name.StartsWith("stind") || name is "ldobj" or "stobj" or "initobj")
        {
            // initobj counts as a store: it writes zeros, but takes no value operand.
            bool store = name.StartsWith("st") || name == "initobj";
            CliType? value = store && name != "initobj" ? Pop() : null;
            var pointer = Pop();
            if (!pointer.IsByRef)
                throw Error(instruction, "Indirect operation requires managed byref");
            if (store && pointer.ReadOnly)
                throw Error(instruction, "Cannot write through a readonly managed reference");
            // The instruction has to agree with the type the pointer refers to: the forms with a type token
            // must name exactly that type, the typed short forms must fit its storage.
            var element = pointer.Element!;
            if (name is "ldobj" or "stobj" or "initobj")
            {
                if (compiler.TokenType(instruction) != element)
                    throw Error(instruction, "Indirect token mismatch");
            }
            else
            {
                // The suffix of the instruction names the element it reads or writes; the first match decides.
                bool valid;
                if (name.EndsWith("r4"))
                    valid = element == CliType.Single;
                else if (name.EndsWith("r8"))
                    valid = element == CliType.Double;
                else if (name.EndsWith("i8"))
                    valid = element.Kind is TypeKind.Int64 or TypeKind.UInt64;
                // ldind.i and stind.i, the native-integer forms, are matched by their full names.
                else if (name is "ldind.i" or "stind.i")
                    valid = element.IsNativeInteger;
                else if (name.EndsWith("ref"))
                    valid = element.IsReference;
                else if (name.EndsWith("i4") || name.EndsWith("u4"))
                    valid = element.Kind is TypeKind.Int32 or TypeKind.UInt32;
                else if (name.EndsWith("i1") || name.EndsWith("u1"))
                    valid = element.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean;
                // What remains are the 16-bit forms: ldind.i2, ldind.u2 and stind.i2.
                else
                    valid = element.Kind is TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16;
                if (!valid)
                    throw Error(instruction, "Indirect opcode/type mismatch");
            }
            if (value != null && !compiler.Accepts(element, value))
                throw Error(instruction, "Indirect store type mismatch");
            if (!store)
                Push(element);
        }
        // ldelema: the address of an array element. Stack: the array, then the index. The type token must be
        // the exact element type of the statically known array type.
        else if (name == "ldelema")
        {
            ArrayIndex();
            var array = Pop();
            var element = AotCompiler.ArrayElement(array, instruction);
            if (compiler.TokenType(instruction) != element)
                throw Error(instruction, "ldelema token mismatch");
            // With the readonly. prefix the resulting pointer is read-only, and marked as read-only for that
            // reason (see CliType.Controlled).
            bool controlled = compiler.ReadOnlyArrayAddress(method, instruction);
            Push(new(TypeKind.ByRef, Element: element, ReadOnly: controlled, Controlled: controlled));
        }
        // ldftn, ldvirtftn: a method pointer, which only a delegate constructor consumes. ldvirtftn also
        // takes the object the method is looked up on; for a struct method that object is the boxed value.
        // The pushed handle carries the row number of the target so that the delegate constructor can find
        // the method again.
        else if (name is "ldftn" or "ldvirtftn")
        {
            var target = compiler.Target(instruction);
            if (name == "ldvirtftn")
            {
                if (target.IsStatic)
                    throw Error(instruction, "ldvirtftn requires an instance method");
                Expect(compiler.DelegateReceiver(target));
            }
            Push(
                new(
                    TypeKind.MethodHandle,
                    Token: System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(target.Identity)
                )
            );
        }
        // Wide constants.
        else if (name == "ldc.i8")
            Push(CliType.Int64);
        else if (name is "ldc.r4" or "ldc.r8")
            Push(name == "ldc.r4" ? CliType.Single : CliType.Double);
        // switch takes its selector off the stack; the successors are handled by the caller.
        else if (name == "switch")
            Expect(CliType.Int32);
        // Arithmetic, comparisons and conversions, in four sub-groups.
        else if (AotCompiler.NumericInstruction(name))
        {
            // conv.*: any number to the stack type the conversion names.
            if (name.StartsWith("conv."))
            {
                var type = Pop();
                if (!type.IsInteger && !type.IsFloat)
                    throw Error(instruction, "Numeric conversion requires a number");
                Push(compiler.Conversion(name).Type);
            }
            // Unary operators keep the operand type. `not` is defined for integers only, ckfinite for
            // floating-point values only.
            else if (name is "neg" or "not" or "ckfinite")
            {
                var type = Pop();
                if (
                    !type.IsInteger && !type.IsFloat
                    || name == "not" && !type.IsInteger
                    || name == "ckfinite" && !type.IsFloat
                )
                    throw Error(instruction, "Invalid numeric unary operand");
                Push(type);
            }
            // ceq, cgt, cgt.un, clt, clt.un (conv.* and ckfinite, which also start with 'c', were handled
            // above). The result is an Int32 that is 0 or 1.
            else if (name.StartsWith('c'))
            {
                // On references cgt.un has one meaning the compiler supports: `reference cgt.un null`, which
                // is how the C# compiler writes "is not null". Ordering two actual references is refused.
                if (
                    name == "cgt.un"
                    && stack.Count >= 2
                    && stack[^1].IsReference
                    && stack[^2].IsReference
                    && stack[^1].Kind != TypeKind.Null
                    && stack[^2].Kind != TypeKind.Null
                )
                    throw Error(instruction, "Reference cgt.un requires a null operand");
                Compare(name is "ceq" or "cgt.un");
                Push(CliType.Int32);
            }
            // Binary operators: add, sub, mul, div, rem, and, or, xor, the shifts, and the .un and .ovf forms.
            // The result has the type of the left operand. Rules: the left operand is a number; a shift takes
            // an integer and an Int32 count, every other operator two operands of the same stack type; and
            // the bitwise, overflow-checked and unsigned forms do not apply to floating-point operands.
            else
            {
                var right = Pop();
                var left = Pop();
                bool shift = name is "shl" or "shr" or "shr.un";
                if (
                    (!left.IsInteger && !left.IsFloat)
                    || (shift ? !left.IsInteger || right != CliType.Int32 : left != right)
                    || left.IsFloat && (name is "and" or "or" or "xor" || name.Contains(".ovf") || name.EndsWith(".un"))
                )
                    throw Error(instruction, "Numeric operand type mismatch");
                Push(left);
            }
        }
        // ldc.i4 in all its forms (ldc.i4.0 ... ldc.i4.8, ldc.i4.m1, ldc.i4.s).
        else if (name.StartsWith("ldc.i4"))
            Push(CliType.Int32);
        // box: a value of the token type becomes a reference to a boxed value. Two special cases: with a
        // reference type as the token (possible in instantiated generic code) the value stays what it is, and
        // boxing a Nullable<T> gives a boxed T.
        else if (name == "box")
        {
            var type = compiler.TokenType(instruction);
            Expect(type);
            Push(type.IsReference ? type : new(TypeKind.Boxed, Element: compiler.NullableElement(type) ?? type));
        }
        // unbox gives a managed pointer to the value inside the box; unbox.any gives the value itself and,
        // with a reference type as the token, acts as a cast.
        else if (name is "unbox" or "unbox.any")
        {
            if (!Pop().IsReference)
                throw Error(instruction, "Unbox requires object reference");
            var type = compiler.TokenType(instruction);
            if (name == "unbox" && !AotCompiler.Boxable(type))
                throw Error(instruction, "unbox requires value type");
            Push(name == "unbox" ? new(TypeKind.ByRef, Element: type) : type);
        }
        // isinst, castclass: any reference in, a reference of the token type out. When the token is a value
        // type (`o is int`), the result is a reference to a boxed value of that type.
        else if (name == "isinst" || name == "castclass")
        {
            if (!Pop().IsReference)
                throw Error(instruction, "Cast requires reference");
            var type = compiler.TokenType(instruction);
            if (!type.IsReference && !AotCompiler.Boxable(type))
                throw Error(instruction, "Unsupported cast target");
            Push(type.IsReference ? type : new(TypeKind.Boxed, Element: type));
        }
        // The instructions that end a protected region. endfilter takes the filter's verdict and must leave
        // nothing else; rethrow and endfinally need an empty stack; throw and leave discard whatever is left.
        else if (name == "endfilter")
        {
            Expect(CliType.Int32);
            if (stack.Count != 0)
                throw Error(instruction, "Nonempty endfilter stack");
        }
        else if (name == "throw")
        {
            Expect(CliType.Exception);
            stack.Clear();
        } // ECMA-335: throw empties the evaluation stack.
        else if (name is "rethrow" or "endfinally")
        {
            if (stack.Count != 0)
                throw Error(instruction, "Nonempty handler exit stack");
        }
        else if (name is "leave" or "leave.s")
            stack.Clear();
        // Static fields. A readonly (initonly) static field may be written, and its address taken as a
        // writable pointer, only inside the static constructor of the class that declares it.
        else if (name == "ldsfld" && !compiler.IsStringEmpty(instruction))
            Push(compiler.StaticField(instruction).Type);
        else if (name == "ldsflda")
            Push(
                new(
                    TypeKind.ByRef,
                    Element: compiler.StaticField(instruction).Type,
                    ReadOnly: compiler.ReadOnlyStaticField(method, instruction)
                )
            );
        else if (name == "stsfld")
        {
            if (compiler.ReadOnlyStaticField(method, instruction))
                throw Error(instruction, "Cannot modify a readonly static field");
            Expect(compiler.StaticField(instruction).Type);
        }
        // A string literal. The only ldsfld that gets this far is the load of string.Empty; the other static
        // loads were handled above.
        else if (name == "ldstr" || name == "ldsfld")
            Push(CliType.String);
        // ldtoken: DataToken returns the type of the handle the token stands for.
        else if (name == "ldtoken")
            Push(compiler.DataToken(instruction));
        else if (name == "ldnull")
            Push(CliType.Null);
        // newarr takes the length and gives an array of the token's element type.
        else if (name == "newarr")
        {
            ArrayIndex();
            Push(compiler.NewArrayType(instruction));
        }
        // ldlen accepts a typed array, System.Array or the null literal. The length is typed Int32 here,
        // although ECMA-335 defines it as a native unsigned integer.
        else if (name == "ldlen")
        {
            if (Pop().Kind is not (TypeKind.Array or TypeKind.ArrayBase or TypeKind.Null))
                throw Error(instruction, "ldlen requires array");
            Push(CliType.Int32);
        }
        // ldelem.*, stelem.*: Stack, from the bottom: the array, the index, and for a store the value. The
        // array must be statically typed. The typed forms must fit the storage of the element type; the forms
        // with a type token (ldelem, stelem) must name the element type exactly.
        else if (name.StartsWith("ldelem") || name.StartsWith("stelem"))
        {
            bool store = name.StartsWith("stelem");
            CliType? value = store ? Pop() : null;
            ArrayIndex();
            var element = AotCompiler.ArrayElement(Pop(), instruction);
            if (
                !AotCompiler.ElementOpcodeMatches(name, element)
                || (name is "ldelem" or "stelem" && compiler.TokenType(instruction) != element)
            )
                throw Error(instruction, "Array element opcode/type mismatch");
            if (store)
            {
                if (!compiler.Accepts(element, value!))
                    throw Error(instruction, "Array store type mismatch");
            }
            else
                Push(element);
        }
        // ldarg: the declared type of the argument. A byref argument that some starg in this method has
        // pointed at stack storage is loaded with the stack mark (Token -1).
        else if (AotCompiler.LoadArg(name))
        {
            int index = AotCompiler.VariableIndex(instruction, "ldarg");
            var type = method.Arguments[index];
            Push(type.IsByRef && stackArguments.Contains(index) ? type with { Token = -1 } : type);
        }
        // ldloc: the declared type of the local, completed with what the stores into it have shown: whether
        // the pointer is read-only, for which of the two reasons, and whether it points at stack storage.
        // The sets describe the local over the whole method, not at this instruction.
        else if (AotCompiler.LoadLocal(name))
        {
            int index = AotCompiler.VariableIndex(instruction, "ldloc");
            var type = method.Locals[index];
            if (readOnlyLocals.Contains(index))
                type = type with { ReadOnly = true, Controlled = !semanticReadOnlyLocals.Contains(index) };
            Push(type.IsByRef && stackLocals.Contains(index) ? type with { Token = -1 } : type);
        }
        // stloc, starg: the value must fit the declared type of the variable, and what it reveals about a
        // byref variable is recorded for the loads.
        else if (AotCompiler.StoreLocal(name) || AotCompiler.StoreArg(name))
        {
            bool isLocal = AotCompiler.StoreLocal(name);
            int index = AotCompiler.VariableIndex(instruction, isLocal ? "stloc" : "starg");
            var expected = isLocal ? method.Locals[index] : method.Arguments[index];
            var actual = Pop();
            // The local signature does not say that a ref local is read-only, so a read-only pointer may be
            // stored into any byref local of the right element type; the local is then remembered as
            // read-only. Arguments get no such treatment: a read-only pointer fits only an argument whose
            // declared type is a read-only byref.
            if (isLocal && actual.IsByRef && actual.ReadOnly)
            {
                expected = expected with { ReadOnly = true };
                if (readOnlyLocals.Add(index))
                    provenanceChanged = true;
                if (!actual.Controlled && semanticReadOnlyLocals.Add(index))
                    provenanceChanged = true;
            }
            if (!compiler.Accepts(expected, actual))
                throw Error(instruction, "Stack type mismatch");
            // A pointer into stack storage makes the variable a carrier of such a pointer.
            if (actual.IsByRef && actual.Token < 0 && (isLocal ? stackLocals : stackArguments).Add(index))
                provenanceChanged = true;
        }
        else if (name == "dup")
        {
            var top = Pop();
            Push(top);
            Push(top);
        }
        else if (name == "pop")
            Pop();
        // ldfld, stfld, ldflda. Stack, from the bottom: the owner, then for stfld the value. The owner is an
        // object reference, a managed pointer to a struct, or a struct value.
        else if (name is "ldfld" or "stfld" or "ldflda")
        {
            var field = compiler.Field(instruction);
            if (name == "stfld")
                Expect(field.Type);
            var owner = Pop();
            // No write through a read-only pointer, and none to a readonly (initonly) field outside a
            // constructor of the class that declares it.
            if (name == "stfld" && (owner.ReadOnly || compiler.ReadOnlyField(method, field)))
                throw Error(instruction, "Cannot modify a readonly field or receiver");
            if (!compiler.Accepts(field.Owner.Type, owner.IsByRef ? owner.Element! : owner))
                throw Error(instruction, "Field receiver type mismatch");
            if (name == "ldfld")
                Push(field.Type);
            // The address of a field inherits from the pointer to its owner: where it points (a field of a
            // stack struct is on the stack; a field of a heap object is not, hence token 0) and whether it
            // is read-only. A readonly field makes the pointer read-only by declaration, so not Controlled.
            if (name == "ldflda")
                Push(
                    new(
                        TypeKind.ByRef,
                        Element: field.Type,
                        Token: owner.IsByRef ? owner.Token : 0,
                        ReadOnly: owner.ReadOnly || compiler.ReadOnlyField(method, field),
                        Controlled: owner.Controlled && !compiler.ReadOnlyField(method, field)
                    )
                );
        }
        // Calls, with the same three kinds of callee as in Validate.
        else if (name is "call" or "callvirt" or "newobj")
        {
            // 1. An intrinsic. intrinsic.Arguments are the types it takes from the stack (receiver first when
            // it has one), intrinsic.Result what it leaves, and intrinsic.Special a tag for the intrinsics
            // that need more than a plain runtime call. Three of them need a check beyond argument types.
            if (compiler.Intrinsic(instruction) is { } intrinsic)
            {
                // A delegate constructor. Stack: the target object (null for a static method), then the
                // method handle. The method the handle names must have a signature the delegate type can
                // call, and the object must be a valid receiver for it.
                if (
                    intrinsic.Special == "delegate_new"
                    && (stack.Count < 2 || !compiler.DelegateTargetCompatible(intrinsic.Result, stack[^1], stack[^2]))
                )
                    throw Error(instruction, "Delegate target has an incompatible managed signature");
                // Array.Copy / CopyTo lowered to the C runtime function ha_array_copy: both arrays must be
                // statically byte[] (or the null literal). The source is argument 0; the destination is
                // argument 2 in the five-argument Copy (source, sourceIndex, destination, ...), else argument 1.
                if (intrinsic.Special.StartsWith("arraycopy") && intrinsic.Runtime == "ha_array_copy")
                {
                    var callArguments = stack.Skip(stack.Count - intrinsic.Arguments.Length).ToArray();
                    foreach (int index in intrinsic.Special == "arraycopy5" ? new[] { 0, 2 } : new[] { 0, 1 })
                        if (
                            callArguments.Length <= index
                            || callArguments[index].Kind != TypeKind.Null
                                && callArguments[index] != new CliType(TypeKind.Array, Element: CliType.Byte)
                        )
                            throw Error(
                                instruction,
                                "Array.Copy/CopyTo currently requires statically typed byte arrays"
                            );
                }
                // The other implementation of the same calls, used when the compiled assembly contains
                // NilFramework.CompilerServices.ArrayCopy`2; it is not limited to byte arrays. The static types
                // of source and destination at this call are reported to the compiler, which generates the
                // conversions each such pair needs (DiscoverArrayCopies, called from the main loop).
                if (intrinsic.Runtime == "ha_managed_array_copy" && stack.Count >= intrinsic.Arguments.Length)
                {
                    var callArguments = stack.Skip(stack.Count - intrinsic.Arguments.Length).ToArray();
                    compiler.RememberArrayCopySite(
                        callArguments[0],
                        callArguments[intrinsic.Special == "arraycopy5" ? 2 : 1]
                    );
                }
                // Take the arguments off the stack, last argument first, as they lie on it.
                for (int i = intrinsic.Arguments.Length - 1; i >= 0; --i)
                {
                    var expected = intrinsic.Arguments[i];
                    // constrained_local: a constrained call of Equals, GetHashCode or ToString that goes to
                    // the struct's own override, with the receiver passed as a pointer. A pointer that is
                    // read-only because of a readonly. prefix is accepted for it.
                    if (i == 0 && intrinsic.Special == "constrained_local" && stack.Count > 0 && stack[^1].Controlled)
                        expected = expected with { ReadOnly = true };
                    Expect(expected);
                }
                if (intrinsic.Result != CliType.Void)
                    Push(intrinsic.Result);
            }
            // 2. The System.Object constructor: it takes the receiver and returns nothing.
            else if (compiler.IsObjectConstructor(instruction))
                Expect(CliType.Object);
            // 3. A method of the compiled assembly.
            else
            {
                var target = compiler.Target(instruction);
                // What the call takes from the stack. target.Arguments starts with the receiver for an
                // instance method; newobj creates the receiver itself, so it is not on the stack.
                var parameters = name == "newobj" ? target.Arguments.Skip(1).ToArray() : target.Arguments;
                // A callvirt with the constrained. prefix: the receiver on the stack is a managed pointer to
                // a value of the constraint type, whatever receiver the target method declares. Such a
                // pointer may be read-only when the constraint type is a reference type, when the target
                // declares a read-only receiver, or when the pointer actually supplied is read-only because
                // of a readonly. prefix.
                if (compiler.ConstrainedReceiver(method, instruction) is { } constrained)
                {
                    // Copy before changing: for call and callvirt `parameters` is the target's own array.
                    parameters = parameters.ToArray();
                    parameters[0] = new(
                        TypeKind.ByRef,
                        Element: constrained,
                        ReadOnly: constrained.IsReference
                            || target.Arguments[0].ReadOnly
                            || stack.Count >= parameters.Length && stack[stack.Count - parameters.Length].Controlled
                    );
                }
                // When at least one argument is a pointer into this method's stack storage, a byref the
                // callee returns may be derived from that argument, so it is given the stack mark too.
                bool returnsStack = stack
                    .Skip(stack.Count - parameters.Length)
                    .Any(argument => argument.IsByRef && argument.Token < 0);
                for (int i = parameters.Length - 1; i >= 0; --i)
                    Expect(parameters[i]);
                // newobj leaves the created object or struct value. The receiver type of a struct constructor
                // is a byref to the struct, so its element type is the value type.
                if (name == "newobj")
                    Push(target.Arguments[0].IsByRef ? target.Arguments[0].Element! : target.Arguments[0]);
                else if (target.Signature.ReturnType != CliType.Void)
                    Push(
                        target.Signature.ReturnType.IsByRef && returnsStack
                            ? target.Signature.ReturnType with
                            {
                                Token = -1,
                            }
                            : target.Signature.ReturnType
                    );
            }
        }
        // ret: a method with a result returns exactly one value of the declared type, and nothing else may be
        // left on the stack. A ref return may not hand out a pointer to a local or argument of this method,
        // whose storage ends with the call.
        else if (name == "ret")
        {
            if (method.Signature.ReturnType.IsByRef && stack.Count > 0 && stack[^1].Token < 0)
                throw Error(instruction, "Byref return escapes method stack storage");
            if (method.Signature.ReturnType != CliType.Void)
                Expect(method.Signature.ReturnType);
            if (stack.Count != 0)
                throw Error(instruction, "Nonempty stack at return");
        }
        // Conditional branches other than switch. brtrue and brfalse test one value, which may be a 32-bit,
        // 64-bit or native integer or a reference (a null test). The others compare two values; of these only
        // beq and bne.un may compare references.
        else if (instruction.Op.FlowControl == FlowControl.Cond_Branch)
        {
            if (name.StartsWith("brtrue") || name.StartsWith("brfalse"))
            {
                var condition = Pop();
                if (
                    condition != CliType.Int32
                    && condition != CliType.Int64
                    && !condition.IsNativeInteger
                    && !condition.IsReference
                )
                    throw Error(instruction, "Invalid branch condition");
            }
            else
                Compare(name.StartsWith("beq") || name.StartsWith("bne.un"));
        }
        // The method header promises a stack depth; the emitter sizes its stack storage by it.
        if (stack.Count > method.MaxStack)
            throw Error(instruction, "MaxStack exceeded");
        return stack.ToArray();
    }

    /// <summary>
    /// Combines the types two control-flow edges deliver for the same stack slot of one instruction into a
    /// type that is valid whichever edge was taken.
    /// </summary>
    /// <param name="instruction">The instruction where the edges meet; used for the error position.</param>
    /// <param name="a">The type recorded so far.</param>
    /// <param name="b">The type the new edge delivers.</param>
    private CliType Merge(Instruction instruction, CliType a, CliType b)
    {
        if (a == b)
            return a;
        // Two pointers to the same element type: keep the more restrictive description. The result points
        // into stack storage if either does (the stack mark -1 is the smaller token), is read-only if either
        // is, and is Controlled only when neither side is read-only by declaration.
        if (a.IsByRef && b.IsByRef && a.Element == b.Element)
            return a with
            {
                Token = Math.Min(a.Token, b.Token),
                ReadOnly = a.ReadOnly || b.ReadOnly,
                Controlled = (a.Controlled || !a.ReadOnly) && (b.Controlled || !b.ReadOnly),
            };
        // Two references: null adapts to the other side; otherwise the nearest type both convert to, which
        // in the last resort is System.Object.
        if (a.IsReference && b.IsReference)
        {
            if (a.Kind == TypeKind.Null)
                return b;
            if (b.Kind == TypeKind.Null)
                return a;
            return compiler.CommonType(a, b);
        }
        // Anything else that differs, such as Int32 on one edge and Int64 on the other, is invalid IL.
        throw Error(instruction, "Stack type mismatch at merge");
    }

    /// <summary>
    /// Checks the variable index of an ldarg, ldloc, stloc or starg instruction.
    /// </summary>
    /// <param name="instruction">The instruction.</param>
    /// <param name="prefix">Its opcode family without a suffix, as <c>AotCompiler.VariableIndex</c> needs it.</param>
    /// <param name="length">The number of arguments or locals of the method.</param>
    private static void Index(Instruction instruction, string prefix, int length)
    {
        int index = AotCompiler.VariableIndex(instruction, prefix);
        if (index < 0 || index >= length)
            throw Error(instruction, "Invalid variable index");
    }

    /// <summary>
    /// Makes the exception for a verification error: the message followed by the IL offset in the usual
    /// IL_xxxx form and the opcode name.
    /// </summary>
    private static CompilationException Error(Instruction instruction, string message) =>
        new($"{message} at IL_{instruction.Offset:x4} ({instruction.Op.Name})");
}
