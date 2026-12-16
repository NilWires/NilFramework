// The code pointers that ldftn and ldvirtftn produce for delegate construction.
//
// A delegate stores a code pointer and a target object, and every invocation path calls the pointer as
// f(ctx, arguments) for a static method or f(ctx, target, arguments) for an instance method, where target is
// an object reference. A static method can be called through its own symbol. An instance method cannot always:
// a struct method expects a byref to the value and the delegate holds a box, and the target object must be
// checked to be of the receiver type. For these this file generates
//   <method>_delegate_bound    a thunk with an object-reference receiver that checks the receiver type, turns a
//                              box into a byref to its payload when needed, and calls the method;
//   <method>_delegate_resolve  for ldvirtftn on a virtual method: a function that returns the bound thunk of the
//                              implementation selected by the run-time type of the receiver.
// RememberDelegatePointer is called for each ldftn/ldvirtftn while method bodies are discovered
// (AotCompiler.cs); the emitter (LlvmEmitter.cs) pushes DelegatePointerSymbol or a call to the resolver.
using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// The instance methods whose address is taken and that therefore need a "_delegate_bound" thunk, by method.
    /// </summary>
    private readonly Dictionary<MethodDefinitionHandle, MethodModel> delegatePointers = [];

    /// <summary>
    /// The virtual methods named by ldvirtftn, which need a "_delegate_resolve" function, by method.
    /// </summary>
    private readonly Dictionary<MethodDefinitionHandle, MethodModel> virtualDelegatePointers = [];

    /// <summary>
    /// The type of the target object a delegate must hold to call an instance method: the declared receiver
    /// type, or the box of the struct when the method is a struct method (its receiver, argument 0, is a byref).
    /// </summary>
    internal CliType DelegateReceiver(MethodModel method)
    {
        var type = method.Arguments[0];
        return type.IsByRef ? new(TypeKind.Boxed, Element: type.Element) : type;
    }

    /// <summary>
    /// The symbol whose address ldftn yields for a method: the method itself when static, otherwise its
    /// "_delegate_bound" thunk.
    /// </summary>
    private static string DelegatePointerSymbol(MethodModel method) =>
        method.IsStatic ? method.Symbol : method.Symbol + "_delegate_bound";

    /// <summary>
    /// Records that the address of a method is taken and requests the thunk or resolver that the address needs.
    /// </summary>
    /// <param name="method">The method named by the instruction.</param>
    /// <param name="virtualPointer">True for ldvirtftn, false for ldftn.</param>
    private void RememberDelegatePointer(MethodModel method, bool virtualPointer)
    {
        // A DllImport has no managed-convention entry point to point at.
        if (method.Native)
            throw new CompilationException("Native method pointers require an explicit managed adapter");
        if (virtualPointer && method.IsStatic)
            throw new CompilationException("ldvirtftn requires an instance method");
        // ldvirtftn on a virtual method of a reference type: the pointer is chosen at run time by the
        // resolver. The thunks of the possible implementations are requested later by PrepareDelegatePointers,
        // once the dispatch table of the method is known.
        if (virtualPointer && IsVirtual(method) && !method.Arguments[0].IsByRef)
        {
            virtualDelegatePointers.TryAdd(method.Identity, method);
            return;
        }
        // From here on the pointer names exactly this method, so it must have a body.
        if (IsAbstract(method))
            throw new CompilationException("Cannot bind an abstract method without virtual dispatch");
        // A static method is called through its own symbol.
        if (method.IsStatic)
            return;
        // A struct method: the delegate target will be a box of the struct, so the box type must exist.
        if (method.Arguments[0].IsByRef)
            RememberBox(method.Arguments[0].Element!);
        else if (!method.Arguments[0].IsReference)
            throw new CompilationException("Delegate receiver requires a reference or boxed value");
        // The thunk tests the receiver type. Receiver types that are tested by a generated function (see
        // InterfaceTest in TypeTests.cs) must be registered for that function to be emitted.
        var receiver = DelegateReceiver(method);
        if (InterfaceTest(receiver))
            interfaceTests.Add(receiver);
        delegatePointers.TryAdd(method.Identity, method);
    }

    /// <summary>
    /// Requests a bound thunk for every implementation that a virtual method named by ldvirtftn can dispatch
    /// to. Runs inside the discovery loop of the compiler after the dispatch tables are updated.
    /// </summary>
    private void PrepareDelegatePointers()
    {
        // dispatch maps a virtual method to its (concrete type, implementing method) pairs.
        foreach (var target in virtualDelegatePointers.Values)
        foreach (var entry in dispatch.GetValueOrDefault(target.Identity) ?? [])
            RememberDelegatePointer(entry.Implementation, false);
    }

    /// <summary>Emits the bound thunks and the virtual resolvers.</summary>
    private void EmitDelegatePointers(StringBuilder output)
    {
        // Bound thunks.
        foreach (var method in delegatePointers.Values)
        {
            var receiver = DelegateReceiver(method);
            var result = method.Signature.ReturnType;
            // The context, the target object, then the method's arguments after the receiver.
            var formals = new[] { "ptr %ctx", "ptr %receiver" }.Concat(
                method.Arguments.Skip(1).Select((argumentType, i) => argumentType.Llvm + " %a" + i)
            );
            output.AppendLine(
                $"define private {result.Llvm} @{DelegatePointerSymbol(method)}({string.Join(",", formals)}) {{\nentry:"
            );
            // The call that tells whether %receiver is of the receiver type: a generated test function
            // where one exists for the type, else the runtime's ha_object_is with the type descriptor.
            string test = InterfaceTest(receiver)
                ? $"@{InterfaceTestSymbol(receiver)}(ptr %receiver)"
                : $"@ha_object_is(ptr %receiver,ptr {TypeInfo(receiver)})";
            // A receiver of the wrong type raises exception kind 12 (InvalidOperationException) and returns
            // the zero value.
            output.AppendLine(
                $"  %valid = call i32 {test}\n  %ok = icmp ne i32 %valid,0\n  br i1 %ok,label %invoke,label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx,i32 12)\n  ret {result.Llvm}{(result == CliType.Void ? "" : " " + result.Zero)}\ninvoke:"
            );
            // The receiver in the form the method expects. For a struct method, EmitBoxedReceiver emits
            // the construction of a managed byref pair that addresses the payload inside the box.
            string receiverValue = method.Arguments[0].IsByRef
                ? EmitBoxedReceiver(output, receiver, "%receiver", "bound")
                : "%receiver";
            var arguments = new[] { "ptr %ctx", method.Arguments[0].Llvm + " " + receiverValue }.Concat(
                method.Arguments.Skip(1).Select((argumentType, i) => argumentType.Llvm + " %a" + i)
            );
            output.AppendLine(
                $"  {(result == CliType.Void ? "" : "%result = ")}call {result.Llvm} @{method.Symbol}({string.Join(",", arguments)})\n  ret {result.Llvm}{(result == CliType.Void ? "" : " %result")}\n}}"
            );
        }
        // Virtual resolvers: a chain of exact-type comparisons over the dispatch table of the method. The first
        // concrete type that equals the type of %receiver selects the thunk of its implementation.
        foreach (var target in virtualDelegatePointers.Values)
        {
            output.AppendLine(
                $"define private ptr @{target.Symbol}_delegate_resolve(ptr %ctx,ptr %receiver) {{\nentry:"
            );
            // Numbers the comparisons to keep value and label names unique.
            int index = 0;
            foreach (var entry in dispatch.GetValueOrDefault(target.Identity) ?? [])
            {
                output.AppendLine(
                    $"  %match{index} = call i32 @ha_object_type_equals(ptr %receiver,ptr {TypeInfo(entry.Type)})\n  %ok{index} = icmp ne i32 %match{index},0\n  br i1 %ok{index},label %found{index},label %next{index}\nfound{index}:\n  ret ptr @{DelegatePointerSymbol(entry.Implementation)}\nnext{index}:"
                );
                index++;
            }
            // No type matched: raise exception kind 12 (InvalidOperationException) and return a null pointer.
            output.AppendLine("  call void @ha_exception_raise(ptr %ctx,i32 12)\n  ret ptr null\n}");
        }
    }
}
