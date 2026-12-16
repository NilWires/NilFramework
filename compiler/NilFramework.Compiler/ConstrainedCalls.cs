// Constrained calls of interface methods: "constrained. T" followed by "callvirt Interface::Method".
//
// The prefix says that the receiver on the stack is a managed pointer to a location of type T, and that the
// call is to be made on T's own implementation of the method. Because T is a concrete type here, the compiler
// selects the implementing method while it discovers the caller (ResolveConstrained) and remembers T for the
// call site. The IL verifier and the emitter read it back (ConstrainedReceiver) to type the receiver and to
// pass it correctly. The System.Object methods are handled in ConstrainedObjects.cs.
using System.Reflection.Emit;
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// The type named by the constrained. prefix of each resolved constrained call, keyed by the symbol of the
    /// calling method and the IL offset of the call instruction.
    /// </summary>
    private readonly Dictionary<(string, int), CliType> constrainedCalls = [];

    /// <summary>
    /// Returns the constrained type recorded for a call instruction, or null when the call was not resolved
    /// as a constrained call by <see cref="ResolveConstrained"/>.
    /// </summary>
    internal CliType? ConstrainedReceiver(MethodModel caller, Instruction call) =>
        constrainedCalls.GetValueOrDefault((caller.Symbol, call.Offset));

    /// <summary>
    /// Applies a constrained. prefix to a call during discovery of the calling method.
    /// </summary>
    /// <param name="call">The call instruction.</param>
    /// <param name="caller">The method that contains it.</param>
    /// <param name="target">The method that the call token resolved to.</param>
    /// <returns>
    /// The method to call: <paramref name="target"/> when the call has no prefix or keeps its target, otherwise
    /// the implementation of the interface method on the constrained type.
    /// </returns>
    private MethodModel ResolveConstrained(Instruction call, MethodModel caller, MethodModel target)
    {
        // A call that is not directly preceded by the constrained. prefix is left alone.
        int index = caller.Instructions.ToList().FindIndex(instruction => instruction.Offset == call.Offset);
        if (index == 0 || caller.Instructions[index - 1].Op != OpCodes.Constrained)
            return target;
        // The prefix and the call form one unit: no branch may target the call and no try, handler or filter
        // region may begin or end at it.
        if (
            caller.Instructions.Any(instruction => instruction.BranchTargets.Contains(call.Offset))
            || caller.Regions.Any(region =>
                region.TryOffset == call.Offset
                || region.TryOffset + region.TryLength == call.Offset
                || region.HandlerOffset == call.Offset
                || region.HandlerOffset + region.HandlerLength == call.Offset
                || region.Kind == ExceptionRegionKind.Filter && region.FilterOffset == call.Offset
            )
        )
            throw new CompilationException(
                "Control flow or exception boundary cannot split constrained prefix and callvirt"
            );
        // IDisposable.Dispose on a struct (Disposal.cs): method resolution in Generics.cs already returns the
        // struct's Dispose method for such a call, so the target is kept and only the type is recorded.
        if (ConstrainedDisposalReceiver(caller, call) is { } disposable)
        {
            constrainedCalls.Add((caller.Symbol, call.Offset), disposable);
            return target;
        }
        // Every other supported case is a callvirt of an instance method of an interface defined in the
        // compiled assembly; target.Arguments[0] is the interface type.
        if (
            call.Op != OpCodes.Callvirt
            || target.IsStatic
            || target.Arguments.Length == 0
            || target.Arguments[0].Definition.IsNil
            || !IsInterface(target.Arguments[0].Definition)
        )
            throw new CompilationException(
                "constrained currently requires an implemented local interface instance method"
            );
        // The type T named by the prefix.
        var constrainedType = TokenType(caller.Instructions[index - 1]);
        // An array type that the interface accepts: the interface method stays the target. An array is a
        // reference type, so the emitter loads the array reference from the pointer and calls on it.
        if (constrainedType.Kind == TypeKind.Array && Accepts(target.Arguments[0], constrainedType))
        {
            constrainedCalls.Add((caller.Symbol, call.Offset), constrainedType);
            return target;
        }
        // T must be a class or struct of the assembly that implements the interface. A struct is tested in
        // its boxed form, the form in which a value is assignable to an interface type.
        if (
            constrainedType.Definition.IsNil
            || (!constrainedType.IsReference && constrainedType.Kind != TypeKind.ValueType)
            || !Accepts(
                target.Arguments[0],
                constrainedType.Kind == TypeKind.ValueType
                    ? new(TypeKind.Boxed, Element: constrainedType)
                    : constrainedType
            )
        )
            throw new CompilationException("constrained receiver does not implement the requested interface");
        // Bind the call to T's implementation of the interface method; the call becomes a direct call.
        var implementation = ResolveImplementation(constrainedType, target);
        constrainedCalls.Add((caller.Symbol, call.Offset), constrainedType);
        return implementation;
    }
}
