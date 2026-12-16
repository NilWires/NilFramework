// Decisions that make the generated code of managed methods cheaper when the compiler runs with managed
// optimization (the optimizeManaged option), plus a few small per-method policies.
//
// Background: a compiled method normally registers a "root frame" with the runtime at entry (ha_roots_push) and
// removes it at exit. The frame is an array of slots that hold the method's object references, so that the
// garbage collector finds them. Registration costs time and stack space in every call. The two analyses here
// find methods that can do without it:
//   - AnalyzeBorrowedRoots: methods that only pass on references their caller already keeps alive;
//   - AnalyzeFrameless:     methods during which no collection can happen at all.
// The emitter (LlvmEmitter.cs) consults the resulting sets when it writes a function prologue. Both run after
// discovery and verification are complete (AotCompiler.cs).
//
// The remaining members decide whether a method triggers the static initialization of its class at entry,
// redirect Thread.Sleep(Timeout.Infinite), recognize an entry point with a string[] parameter and choose the
// LLVM inlining attribute.
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// The methods found by <see cref="AnalyzeBorrowedRoots"/>. Unless stack traces are enabled, such a method
    /// registers no root frame and is emitted with internal linkage.
    /// </summary>
    private readonly HashSet<MethodDefinitionHandle> borrowedRoots = [];

    /// <summary>
    /// True when a value of this type is or contains an object reference: a reference type, a struct with a
    /// reference field at any depth, or a managed pointer to either.
    /// </summary>
    private bool ContainsReferences(CliType type) =>
        type.IsReference
        || (
            type.IsByRef
                ? ContainsReferences(type.Element!)
                : type.Kind == TypeKind.ValueType && ReferencePaths(Layout(type)).Any()
        );

    // A borrowed frame can only forward references already rooted by its caller.
    // No loaded heap references, reference-valued returns, out-ref writes, EH or
    // address-taken/virtual callbacks. Unknown IL falls back to the full frame.
    /// <summary>
    /// Fills <see cref="borrowedRoots"/>. The rules are stated in the comment above; the code applies them in
    /// three steps: exclude methods by what they are, then by the types they handle, then by their instructions.
    /// </summary>
    /// <param name="bodies">The verified bodies; a method without one (abstract) is not considered.</param>
    private void AnalyzeBorrowedRoots(Dictionary<MethodDefinitionHandle, VerifiedBody> bodies)
    {
        if (!objects || !optimizeManaged)
            return;
        // Methods whose address is taken with ldftn anywhere in the program. They can be called
        // through a delegate, from a caller that this analysis does not see.
        var addressed = new HashSet<MethodDefinitionHandle>();
        foreach (var owner in methods.Values.Where(method => !method.Native))
        {
            activeMethod = owner;
            foreach (var instruction in owner.Instructions.Where(instruction => instruction.Op == OpCodes.Ldftn))
                addressed.Add(Target(instruction).Identity);
        }
        foreach (var method in methods.Values.Where(method => !method.Native && bodies.ContainsKey(method.Identity)))
        {
            // Target, Field and Intrinsic below resolve tokens in the context of activeMethod.
            activeMethod = method;
            // Step 1, the method itself. Excluded are:
            //   - the program entry and methods exported to native code, which have no managed caller;
            //   - methods with exception regions (try/catch/finally);
            //   - virtual methods and methods whose address is taken, which can be called indirectly;
            //   - methods whose name ends in ".Dispose", and static constructors;
            //   - methods that return a reference, a struct containing references or a managed pointer;
            //   - constructors of classes (a struct constructor receives "this" as a managed pointer).
            if (
                method.Symbol == "ha_entry"
                || marshalExports.ContainsKey(method.Identity)
                || method.Regions.Length != 0
                || IsVirtual(method)
                || addressed.Contains(method.Identity)
                || method.Name.EndsWith(".Dispose")
                || metadata.GetString(metadata.GetMethodDefinition(method.Handle).Name) == ".cctor"
                || ContainsReferences(method.Signature.ReturnType)
                || method.Signature.ReturnType.IsByRef
                || (method.IsConstructor && !method.Arguments[0].IsByRef)
            )
                continue;
            // Step 2, the types of everything the method holds: its arguments, its locals and every value
            // the verifier saw on the evaluation stack (Inputs). None may be a struct that contains references
            // or a managed pointer to something that contains references. Plain object references are allowed.
            if (
                method
                    .Arguments.Concat(method.Locals)
                    .Concat(bodies[method.Identity].Inputs.Values.SelectMany(stack => stack))
                    .Any(type =>
                        (type.IsByRef && ContainsReferences(type.Element!))
                        || (type.Kind == TypeKind.ValueType && ContainsReferences(type))
                    )
            )
                continue;
            // Step 3, the instructions. Only the instructions named below are accepted; any other one
            // disqualifies the method.
            bool safe = true;
            foreach (var instruction in method.Instructions)
            {
                string opcodeName = instruction.Op.Name!;
                // Field access is accepted for fields without references: reading a reference from the heap
                // would produce one that no caller has rooted, and storing one is excluded likewise.
                if (opcodeName is "ldfld" or "stfld" or "ldflda")
                {
                    if (ContainsReferences(Field(instruction).Type))
                        safe = false;
                }
                else if (opcodeName is "call" or "callvirt" or "newobj")
                {
                    // Intrinsics and new object() are not analyzed.
                    if (Intrinsic(instruction) != null || IsObjectConstructor(instruction))
                    {
                        safe = false;
                        break;
                    }
                    // A call is accepted when it cannot hand a new reference to this method: the callee returns
                    // no reference and no managed pointer and takes no managed pointer to something with
                    // references (through which it could store one). newobj is accepted only for a struct
                    // without references, whose constructor receives a managed pointer as its first argument.
                    var target = Target(instruction);
                    if (
                        ContainsReferences(target.Signature.ReturnType)
                        || target.Signature.ReturnType.IsByRef
                        || target.Arguments.Any(argument => argument.IsByRef && ContainsReferences(argument.Element!))
                        || (
                            opcodeName == "newobj"
                            && (!target.Arguments[0].IsByRef || ContainsReferences(target.Arguments[0].Element!))
                        )
                    )
                        safe = false;
                }
                // Everything else has to be on this list: argument and local access (the prefixes also cover
                // ldarga and ldloca), constants, numeric conversions, stack manipulation, return, integer and
                // floating-point arithmetic, bit operations, comparisons, switch and branches.
                else if (
                    !(
                        opcodeName.StartsWith("ldarg")
                        || opcodeName.StartsWith("ldloc")
                        || opcodeName.StartsWith("starg")
                        || opcodeName.StartsWith("stloc")
                        || opcodeName.StartsWith("ldc.")
                        || opcodeName.StartsWith("conv.")
                        || opcodeName
                            is "nop"
                                or "dup"
                                or "pop"
                                or "ret"
                                or "ldnull"
                                or "add"
                                or "sub"
                                or "mul"
                                or "div"
                                or "div.un"
                                or "rem"
                                or "rem.un"
                                or "and"
                                or "or"
                                or "xor"
                                or "shl"
                                or "shr"
                                or "shr.un"
                                or "neg"
                                or "not"
                                or "ceq"
                                or "cgt"
                                or "cgt.un"
                                or "clt"
                                or "clt.un"
                                or "switch"
                        || instruction.Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch
                    )
                )
                    safe = false;
                if (!safe)
                    break;
            }
            if (safe)
                borrowedRoots.Add(method.Identity);
        }
    }

    /// <summary>
    /// The methods found by <see cref="AnalyzeFrameless"/>: they cannot allocate, so they register no root
    /// frame (unless stack traces are enabled).
    /// </summary>
    private readonly HashSet<MethodDefinitionHandle> frameless = [];

    // Only an allocation starts a collection, and objects do not move. A method that cannot allocate
    // therefore has nothing to protect: what it reads from fields and arrays stays reachable from where it
    // was read, and it registers no root frame, whoever calls it. It may fail (a null receiver, an index
    // out of range): the runtime allocates that exception, and the method then returns without using a
    // reference again, which is why a method with handlers is not accepted. Calls are accepted to methods
    // of the same kind only. A class that is initialized at method entry may run a static constructor there.
    /// <summary>
    /// Fills <see cref="frameless"/>. First every method is judged by its own instructions and the methods it
    /// calls are noted; then methods that call a method outside the candidate set are removed until the set
    /// is stable.
    /// </summary>
    /// <param name="bodies">The verified bodies; a method without one (abstract) is not considered.</param>
    private void AnalyzeFrameless(Dictionary<MethodDefinitionHandle, VerifiedBody> bodies)
    {
        if (!objects || !optimizeManaged)
            return;
        // Each method that passes the local test, with the methods it calls directly.
        var candidates = new Dictionary<MethodDefinitionHandle, List<MethodDefinitionHandle>>();
        foreach (var method in methods.Values.Where(method => !method.Native && bodies.ContainsKey(method.Identity)))
        {
            activeMethod = method;
            // Excluded outright: the program entry, methods exported to native code, methods with exception
            // regions, static constructors, and methods that run their class's static initialization at entry.
            // A method whose identity is already a candidate is not examined again.
            if (
                method.Symbol == "ha_entry"
                || marshalExports.ContainsKey(method.Identity)
                || method.Regions.Length != 0
                || candidates.ContainsKey(method.Identity)
                || metadata.GetString(metadata.GetMethodDefinition(method.Handle).Name) == ".cctor"
                || InitializeOnMethodEntry(method)
            )
                continue;
            var calls = new List<MethodDefinitionHandle>();
            bool safe = true;
            foreach (var instruction in method.Instructions)
            {
                string opcodeName = instruction.Op.Name!;
                // A call of System.Object's constructor (from the constructor of a derived class) is ignored.
                if (opcodeName == "call" && IsObjectConstructor(instruction))
                    continue;
                if (opcodeName is "call" or "callvirt")
                {
                    // Intrinsics are not analyzed. Native methods and virtually dispatched calls have targets
                    // this analysis cannot follow. A direct managed call is recorded and judged in the
                    // second phase. newobj is not on any list here, so a method that creates objects fails.
                    if (Intrinsic(instruction) != null)
                    {
                        safe = false;
                        break;
                    }
                    var target = Target(instruction);
                    if (target.Native || (opcodeName == "callvirt" && IsVirtual(target)))
                    {
                        safe = false;
                        break;
                    }
                    calls.Add(target.Identity);
                }
                // Everything else has to be on this list. Compared with the list of AnalyzeBorrowedRoots it
                // excludes taking the address of an argument or local (ldarga, ldloca) and adds what reads and
                // writes existing objects without allocating: ldfld, stfld, ldlen, the element loads of the
                // primitive types and of references, and the element stores of the primitive types.
                // stelem.ref, ldflda, ldelema and static field access are not on the list.
                else if (
                    !(
                        opcodeName.StartsWith("ldarg") && !opcodeName.StartsWith("ldarga")
                        || opcodeName.StartsWith("ldloc") && !opcodeName.StartsWith("ldloca")
                        || opcodeName.StartsWith("starg")
                        || opcodeName.StartsWith("stloc")
                        || opcodeName.StartsWith("ldc.")
                        || opcodeName.StartsWith("conv.")
                        || opcodeName
                            is "nop"
                                or "dup"
                                or "pop"
                                or "ret"
                                or "ldnull"
                                or "ldfld"
                                or "stfld"
                                or "ldlen"
                                or "ldelem.i1"
                                or "ldelem.u1"
                                or "ldelem.i2"
                                or "ldelem.u2"
                                or "ldelem.i4"
                                or "ldelem.u4"
                                or "ldelem.i8"
                                or "ldelem.r4"
                                or "ldelem.r8"
                                or "ldelem.ref"
                                or "stelem.i1"
                                or "stelem.i2"
                                or "stelem.i4"
                                or "stelem.i8"
                                or "stelem.r4"
                                or "stelem.r8"
                                or "add"
                                or "sub"
                                or "mul"
                                or "div"
                                or "div.un"
                                or "rem"
                                or "rem.un"
                                or "and"
                                or "or"
                                or "xor"
                                or "shl"
                                or "shr"
                                or "shr.un"
                                or "neg"
                                or "not"
                                or "ceq"
                                or "cgt"
                                or "cgt.un"
                                or "clt"
                                or "clt.un"
                                or "switch"
                        || instruction.Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch
                    )
                )
                {
                    safe = false;
                    break;
                }
            }
            if (safe)
                candidates.Add(method.Identity, calls);
        }
        // Second phase: a candidate that calls a non-candidate could reach an allocation through it. Remove
        // such methods, and repeat, because each removal can disqualify the callers of the removed method.
        for (bool changed = true; changed; )
        {
            changed = false;
            foreach (
                var pair in candidates
                    .Where(candidate => candidate.Value.Any(callee => !candidates.ContainsKey(callee)))
                    .ToArray()
            )
            {
                candidates.Remove(pair.Key);
                changed = true;
            }
        }
        foreach (var identity in candidates.Keys)
            frameless.Add(identity);
    }

    // A class that the C# compiler marked beforefieldinit (it has no explicit static constructor) has to be
    // initialized before its first static field is used, not before its methods run; every static field access
    // makes sure of that itself. Optimized code therefore does not ask again at the entry of each of its methods.
    /// <summary>
    /// Whether the code of <paramref name="method"/> has to make sure at entry that the static initialization of its
    /// class has run. The emitter additionally requires that the class has static storage at all.
    /// </summary>
    private bool InitializeOnMethodEntry(MethodModel method)
    {
        // Unoptimized code asks at the entry of every method.
        if (!optimizeManaged)
            return true;
        var owner = metadata.GetMethodDefinition(method.Handle).GetDeclaringType();
        if ((metadata.GetTypeDefinition(owner).Attributes & System.Reflection.TypeAttributes.BeforeFieldInit) != 0)
            return false;
        // Without beforefieldinit the class has an explicit static constructor, which the CLI runs at the first
        // access to a static member or the first constructor call. Accordingly static methods and constructors
        // ask at entry, and so does every method of a struct. An instance method of a class does not.
        return method.IsStatic || method.IsConstructor || IsValueType(owner);
    }

    // Thread.Sleep(Timeout.Infinite) parks the program: handlers and timers go on running. A finite Sleep only
    // waits and must not bring the scheduler into a program that has no use for it, so the two are different
    // methods, and the call with the constant is directed to the one that parks.
    /// <summary>
    /// Given the resolved target of a call whose argument is the constant -1 (discovery in AotCompiler.cs
    /// calls this only when the preceding instruction is ldc.i4.m1), returns the framework's <c>Park</c> method
    /// when the target is <c>System.Threading.Thread.Sleep(int)</c> and the option
    /// <see cref="ParkInfiniteSleep"/> is on. Otherwise returns <paramref name="sleep"/> unchanged.
    /// </summary>
    private MethodModel ParkTarget(MethodModel sleep)
    {
        if (
            !ParkInfiniteSleep
            || sleep.Native
            || sleep.Name != "System.Threading.Thread.Sleep"
            || sleep.Arguments.Length != 1
            || sleep.Arguments[0] != CliType.Int32
        )
            return sleep;
        // Park is looked up by name in the class that declares Sleep. A Thread class without one keeps Sleep.
        var owner = metadata.GetMethodDefinition(sleep.Handle).GetDeclaringType();
        foreach (var methodHandle in metadata.GetTypeDefinition(owner).GetMethods())
            if (metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Park")
                return Discover(methodHandle);
        return sleep;
    }

    /// <summary>
    /// True when <paramref name="method"/> is the program entry and has the form <c>static Main(string[] args)</c>.
    /// The emitter then defines the entry function without that parameter and uses null for it, and the debug
    /// map reports no entry arguments.
    /// </summary>
    private bool EntryTakesArguments(MethodModel method) =>
        objects
        && method.Symbol == "ha_entry"
        && method.IsStatic
        && method.Arguments.Length == 1
        && method.Arguments[0].Kind == TypeKind.Array
        && method.Arguments[0].Element == CliType.String;

    /// <summary>
    /// The LLVM function attribute that controls inlining of a method: <c>noinline</c> without managed
    /// optimization or for a method marked MethodImplOptions.NoInlining, <c>alwaysinline</c> for one marked
    /// AggressiveInlining, and no attribute (LLVM decides) otherwise.
    /// </summary>
    private string InlinePolicy(MethodModel method)
    {
        if (
            !optimizeManaged
            || (metadata.GetMethodDefinition(method.Handle).ImplAttributes & MethodImplAttributes.NoInlining) != 0
        )
            return "noinline";
        return
            (metadata.GetMethodDefinition(method.Handle).ImplAttributes & MethodImplAttributes.AggressiveInlining) != 0
            ? "alwaysinline"
            : "";
    }
}
