using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;

namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private readonly HashSet<MethodDefinitionHandle> borrowedRoots = [];
    private bool ContainsReferences(CliType t) => t.IsReference ||
        (t.IsByRef ? ContainsReferences(t.Element!) : t.Kind==TypeKind.ValueType && ReferencePaths(Layout(t)).Any());

    // A borrowed frame can only forward references already rooted by its caller.
    // No loaded heap references, reference-valued returns, out-ref writes, EH or
    // address-taken/virtual callbacks. Unknown IL falls back to the full frame.
    private void AnalyzeBorrowedRoots(Dictionary<MethodDefinitionHandle,VerifiedBody> bodies)
    {
        if(!objects || !optimizeManaged) return;
        var addressed=new HashSet<MethodDefinitionHandle>();
        foreach(var owner in methods.Values.Where(m=>!m.Native)) {
            activeMethod=owner;
            foreach(var ins in owner.Instructions.Where(i=>i.Op==OpCodes.Ldftn)) addressed.Add(Target(ins).Identity);
        }
        foreach(var m in methods.Values.Where(m=>!m.Native && bodies.ContainsKey(m.Identity))) {
            activeMethod=m;
            if(m.Symbol=="ha_entry" || marshalExports.ContainsKey(m.Identity) || m.Regions.Length!=0 || IsVirtual(m) || addressed.Contains(m.Identity) ||
                m.Name.EndsWith(".Dispose") || metadata.GetString(metadata.GetMethodDefinition(m.Handle).Name)==".cctor" || ContainsReferences(m.Signature.ReturnType) ||
                m.Signature.ReturnType.IsByRef || (m.IsConstructor && !m.Arguments[0].IsByRef)) continue;
            if(m.Arguments.Concat(m.Locals).Concat(bodies[m.Identity].Inputs.Values.SelectMany(s=>s))
                .Any(t=>(t.IsByRef && ContainsReferences(t.Element!)) || (t.Kind==TypeKind.ValueType && ContainsReferences(t)))) continue;
            bool safe=true;
            foreach(var ins in m.Instructions) {
                string n=ins.Op.Name!;
                if(n is "ldfld" or "stfld" or "ldflda") { if(ContainsReferences(Field(ins).Type)) safe=false; }
                else if(n is "call" or "callvirt" or "newobj") {
                    if(Intrinsic(ins)!=null || IsObjectConstructor(ins)) { safe=false; break; }
                    var target=Target(ins);
                    if(ContainsReferences(target.Signature.ReturnType) || target.Signature.ReturnType.IsByRef ||
                        target.Arguments.Any(t=>t.IsByRef && ContainsReferences(t.Element!)) ||
                        (n=="newobj" && (!target.Arguments[0].IsByRef || ContainsReferences(target.Arguments[0].Element!)))) safe=false;
                }
                else if(!(n.StartsWith("ldarg") || n.StartsWith("ldloc") || n.StartsWith("starg") || n.StartsWith("stloc") ||
                    n.StartsWith("ldc.") || n.StartsWith("conv.") || n is "nop" or "dup" or "pop" or "ret" or "ldnull" or
                    "add" or "sub" or "mul" or "div" or "div.un" or "rem" or "rem.un" or "and" or "or" or "xor" or
                    "shl" or "shr" or "shr.un" or "neg" or "not" or "ceq" or "cgt" or "cgt.un" or "clt" or "clt.un" or "switch" ||
                    ins.Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch)) safe=false;
                if(!safe) break;
            }
            if(safe) borrowedRoots.Add(m.Identity);
        }
    }
    private readonly HashSet<MethodDefinitionHandle> frameless = [];
    // Only an allocation starts a collection, and objects do not move. A method that cannot allocate
    // therefore has nothing to protect: what it reads from fields and arrays stays reachable from where it
    // was read, and it registers no root frame, whoever calls it. It may fail (a null receiver, an index
    // out of range): the runtime allocates that exception, and the method then returns without using a
    // reference again, which is why a method with handlers is not accepted. Calls are accepted to methods
    // of the same kind only. A class that is initialized at method entry may run a static constructor there.
    private void AnalyzeFrameless(Dictionary<MethodDefinitionHandle,VerifiedBody> bodies)
    {
        if(!objects || !optimizeManaged) return;
        var candidates=new Dictionary<MethodDefinitionHandle,List<MethodDefinitionHandle>>();
        foreach(var m in methods.Values.Where(m=>!m.Native && bodies.ContainsKey(m.Identity))) {
            activeMethod=m;
            if(m.Symbol=="ha_entry" || marshalExports.ContainsKey(m.Identity) || m.Regions.Length!=0 || candidates.ContainsKey(m.Identity) ||
                metadata.GetString(metadata.GetMethodDefinition(m.Handle).Name)==".cctor" || InitializeOnMethodEntry(m)) continue;
            var calls=new List<MethodDefinitionHandle>(); bool safe=true;
            foreach(var ins in m.Instructions) {
                string n=ins.Op.Name!;
                if(n=="call" && IsObjectConstructor(ins)) continue;
                if(n is "call" or "callvirt") {
                    if(Intrinsic(ins)!=null) { safe=false; break; }
                    var target=Target(ins);
                    if(target.Native || (n=="callvirt" && IsVirtual(target))) { safe=false; break; }
                    calls.Add(target.Identity);
                }
                else if(!(n.StartsWith("ldarg") && !n.StartsWith("ldarga") || n.StartsWith("ldloc") && !n.StartsWith("ldloca") || n.StartsWith("starg") || n.StartsWith("stloc") ||
                    n.StartsWith("ldc.") || n.StartsWith("conv.") || n is "nop" or "dup" or "pop" or "ret" or "ldnull" or "ldfld" or "stfld" or "ldlen" or
                    "ldelem.i1" or "ldelem.u1" or "ldelem.i2" or "ldelem.u2" or "ldelem.i4" or "ldelem.u4" or "ldelem.i8" or "ldelem.r4" or "ldelem.r8" or "ldelem.ref" or
                    "stelem.i1" or "stelem.i2" or "stelem.i4" or "stelem.i8" or "stelem.r4" or "stelem.r8" or
                    "add" or "sub" or "mul" or "div" or "div.un" or "rem" or "rem.un" or "and" or "or" or "xor" or
                    "shl" or "shr" or "shr.un" or "neg" or "not" or "ceq" or "cgt" or "cgt.un" or "clt" or "clt.un" or "switch" ||
                    ins.Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch)) { safe=false; break; }
            }
            if(safe) candidates.Add(m.Identity,calls);
        }
        for(bool changed=true;changed;) {
            changed=false;
            foreach(var pair in candidates.Where(p=>p.Value.Any(t=>!candidates.ContainsKey(t))).ToArray()) { candidates.Remove(pair.Key); changed=true; }
        }
        foreach(var identity in candidates.Keys) frameless.Add(identity);
    }
    // A class that the C# compiler marked beforefieldinit (it has no explicit static constructor) has to be
    // initialized before its first static field is used, not before its methods run; every static field access
    // makes sure of that itself. Optimized code therefore does not ask again at the entry of each of its methods.
    private bool InitializeOnMethodEntry(MethodModel m)
    {
        if (!optimizeManaged) return true;
        var owner = metadata.GetMethodDefinition(m.Handle).GetDeclaringType();
        if ((metadata.GetTypeDefinition(owner).Attributes & System.Reflection.TypeAttributes.BeforeFieldInit) != 0) return false;
        return m.IsStatic || m.IsConstructor || IsValueType(owner);
    }
    // Thread.Sleep(Timeout.Infinite) parks the program: handlers and timers go on running. A finite Sleep only
    // waits and must not bring the scheduler into a program that has no use for it, so the two are different
    // methods, and the call with the constant is directed to the one that parks.
    private MethodModel ParkTarget(MethodModel sleep)
    {
        if (!ParkInfiniteSleep || sleep.Native || sleep.Name != "System.Threading.Thread.Sleep" || sleep.Arguments.Length != 1 || sleep.Arguments[0] != CliType.Int32) return sleep;
        var owner = metadata.GetMethodDefinition(sleep.Handle).GetDeclaringType();
        foreach (var h in metadata.GetTypeDefinition(owner).GetMethods())
            if (metadata.GetString(metadata.GetMethodDefinition(h).Name) == "Park") return Discover(h);
        return sleep;
    }
    private bool EntryTakesArguments(MethodModel m) => objects && m.Symbol=="ha_entry" && m.IsStatic && m.Arguments.Length==1 &&
        m.Arguments[0].Kind==TypeKind.Array && m.Arguments[0].Element==CliType.String;
    private string InlinePolicy(MethodModel m)
    {
        if(!optimizeManaged || (metadata.GetMethodDefinition(m.Handle).ImplAttributes&MethodImplAttributes.NoInlining)!=0) return "noinline";
        return (metadata.GetMethodDefinition(m.Handle).ImplAttributes&MethodImplAttributes.AggressiveInlining)!=0 ? "alwaysinline" : "";
    }
}
