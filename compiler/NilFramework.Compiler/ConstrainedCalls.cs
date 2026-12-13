using System.Reflection.Emit;
using System.Reflection.Metadata;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler {
    private readonly Dictionary<(string,int),CliType> constrainedCalls=[];
    internal CliType? ConstrainedReceiver(MethodModel caller,Instruction call)=>constrainedCalls.GetValueOrDefault((caller.Symbol,call.Offset));
    private MethodModel ResolveConstrained(Instruction call,MethodModel caller,MethodModel target) {
        int index=caller.Instructions.ToList().FindIndex(i=>i.Offset==call.Offset);
        if(index==0 || caller.Instructions[index-1].Op!=OpCodes.Constrained)return target;
        if(caller.Instructions.Any(i=>i.BranchTargets.Contains(call.Offset)) || caller.Regions.Any(r=>r.TryOffset==call.Offset || r.TryOffset+r.TryLength==call.Offset || r.HandlerOffset==call.Offset || r.HandlerOffset+r.HandlerLength==call.Offset || r.Kind==ExceptionRegionKind.Filter && r.FilterOffset==call.Offset))throw new CompilationException("Control flow or exception boundary cannot split constrained prefix and callvirt");
        if (ConstrainedDisposalReceiver(caller, call) is { } disposable) {
            constrainedCalls.Add((caller.Symbol,call.Offset),disposable);
            return target;
        }
        if(call.Op!=OpCodes.Callvirt || target.IsStatic || target.Arguments.Length==0 || target.Arguments[0].Definition.IsNil || !IsInterface(target.Arguments[0].Definition))
            throw new CompilationException("constrained currently requires an implemented local interface instance method");
        var concrete=TokenType(caller.Instructions[index-1]);
        if(concrete.Kind==TypeKind.Array && Accepts(target.Arguments[0],concrete)) {
            constrainedCalls.Add((caller.Symbol,call.Offset),concrete);return target;
        }
        if(concrete.Definition.IsNil || (!concrete.IsReference && concrete.Kind!=TypeKind.ValueType) || !Accepts(target.Arguments[0],concrete.Kind==TypeKind.ValueType ? new(TypeKind.Boxed,Element:concrete) : concrete))
            throw new CompilationException("constrained receiver does not implement the requested interface");
        var implementation=ResolveImplementation(concrete,target);
        constrainedCalls.Add((caller.Symbol,call.Offset),concrete);
        return implementation;
    }
}
