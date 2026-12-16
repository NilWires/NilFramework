// Marshalled callbacks: delegates that C code invokes through a token, with strings and structs in wire form.
//
// CallbackRuntime.RegisterMarshalled<T>(delegate) is recognised in Callbacks.cs, which asks MarshalCallbackName
// (Marshalling.cs) for the base name "ha_mcb_N" of the delegate type T. For each such type this file emits:
//   @N_signature       the HaMarshalSignature constant (result and argument descriptors) that the C caller
//                      must present to ha_callback_invoke_marshaled; the interop header exports its name;
//   @N_register        the function that the RegisterMarshalled call site calls; it returns the token;
//   @N_marshal_visit   the visitor the runtime calls for each delegate of the invocation list when C invokes the
//                      token: it converts wire arguments to managed values, calls the target, converts the
//                      result back;
//   @N_managed_visit   the visitor that calls one target with managed values;
//   @N_invoke          a function that invokes a delegate of this type with managed values and no conversion.
//                      The Invoke routing in DelegateIntrinsics.cs selects the functions of ManagedDelegates.cs
//                      or Callbacks.cs for delegate calls and does not refer to this one.
// A visitor has the runtime type HaCallbackVisitor (nilframework_callbacks.h):
//   void visit(ctx, method, target, is_static, args, result)
// where method is the code pointer of one delegate in the invocation list and target is its receiver object.
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Emits the signature constant, the registration function, the two visitors and the invoke function of
    /// every delegate type in <see cref="marshalCallbacks"/>.
    /// </summary>
    private void EmitMarshalCallbacks(StringBuilder moduleText)
    {
        foreach (var (type, name) in marshalCallbacks)
        {
            var (result, parameters) = DelegateSignature(type);
            // The managed type of every slot of the value block: the parameters, then the result if any.
            var slotTypes = parameters.ToList();
            if (result != CliType.Void)
                slotTypes.Add(result);
            string storage = EmitMarshalStorage(moduleText, name, slotTypes);
            // The four argument entries of the signature, unused ones null.
            var descriptors = parameters
                .Select(parameterType => "ptr @" + MarshalTypeInfo(parameterType))
                .Concat(Enumerable.Repeat("ptr null", 4 - parameters.Length));
            // The signature constant: { result descriptor, argument count, argument descriptors }.
            moduleText.AppendLine(
                $"@{name}_signature = constant %ha_marshal_signature {{ptr @{MarshalTypeInfo(result)},i32 {parameters.Length},[4 x ptr] [{string.Join(",", descriptors)}]}}"
            );
            // The registration function. ha_callback_register_marshaled checks that the delegate has exactly
            // this delegate type, stores it in a callback slot with the signature and the marshalling visitor,
            // and returns the slot token, or raises a managed exception and returns 0.
            moduleText.AppendLine(
                $"define internal i32 @{name}_register(ptr %ctx,ptr %delegate) {{\nentry:\n  %token = call i32 @ha_callback_register_marshaled(ptr %ctx,ptr %delegate,ptr {TypeInfo(type)},ptr @{name}_signature,ptr @{name}_marshal_visit)\n  ret i32 %token\n}}"
            );
            // An ordinary managed delegate Invoke uses managed storage directly;
            // it never serializes strings merely to call another C# method.
            // The managed visitor: %args points to a value block of the storage type and %result to the slot
            // that receives the managed result.
            moduleText.AppendLine(
                $"define internal void @{name}_managed_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) noinline {{\nentry:"
            );
            // Load every managed argument %a{i} from its slot in the block.
            for (int i = 0; i < parameters.Length; i++)
                moduleText.AppendLine(
                    $"  %p{i} = getelementptr %{storage},ptr %args,i32 0,i32 {i}\n  %a{i} = load {parameters[i].Llvm},ptr %p{i}"
                );
            // The delegate records whether its method is static. The two cases need different indirect calls:
            // an instance method takes the target object as its first argument after the context.
            moduleText.AppendLine(
                "  %is_static = icmp ne i32 %static,0\n  br i1 %is_static,label %static_call,label %instance_call"
            );
            // Emit the block "static_call" and then the block "instance_call".
            foreach (bool isStatic in new[] { true, false })
            {
                string label = isStatic ? "static" : "instance";
                var args = new List<string> { "ptr %ctx" };
                if (!isStatic)
                    args.Add("ptr %target");
                args.AddRange(parameters.Select((parameterType, i) => parameterType.Llvm + " %a" + i));
                moduleText.AppendLine(
                    $"{label}_call:\n  {(result == CliType.Void ? "" : "%" + label + "_result = ")}call {result.Llvm} %method({string.Join(",", args)})"
                );
                if (result != CliType.Void)
                    moduleText.AppendLine($"  store {result.Llvm} %{label}_result,ptr %result");
                moduleText.AppendLine("  ret void");
            }
            moduleText.AppendLine("}");
            // The marshalling visitor, called by the runtime when C invokes the token. Here %args is an array
            // of 8-byte HaCallbackValue cells: cells 0..3 hold the arguments (a scalar in place, or a pointer to
            // the wire value of a string or struct) and %result is one such cell for the result.
            moduleText.AppendLine(
                $"define internal void @{name}_marshal_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) noinline {{\nentry:"
            );
            MarshalScopeAlloc(moduleText, storage);
            // Cell 4, after the four argument cells, holds the pointer to the caller's marshal frame
            // (ha_callback_invoke_marshaled stores it there).
            moduleText.AppendLine(
                "  %frame_slot = getelementptr i64,ptr %args,i32 4\n  %frame = load ptr,ptr %frame_slot,align 8"
            );
            // %m{i}: the address of slot i in the managed value block.
            for (int i = 0; i < slotTypes.Count; i++)
                moduleText.AppendLine($"  %m{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}");
            // Numbers the checked steps of this function (see MarshalCheck). A failed step raises a managed
            // exception and returns; the runtime reports it to the C caller as a callback status.
            int id = 0;
            // Register the value block as a garbage collection root.
            MarshalCheck(
                moduleText,
                $"call i32 @ha_marshal_scope_enter(ptr %ctx,ptr %scope,ptr %storage,ptr @{storage}_info)",
                id++,
                "  ret void",
                false
            );
            // Convert every argument from its cell to the managed block. ha_marshal_unpack is used for scalars
            // too: it copies them from the cell.
            for (int i = 0; i < parameters.Length; i++)
            {
                moduleText.AppendLine($"  %slot{i} = getelementptr i64,ptr %args,i32 {i}");
                // Where the wire value is: the cell itself for a scalar, or the address stored in the
                // cell for a string or struct.
                string source = "%slot" + i;
                if (ComplexMarshal(parameters[i]))
                {
                    moduleText.AppendLine($"  %wire{i} = load ptr,ptr %slot{i},align 8");
                    source = "%wire" + i;
                }
                MarshalCheck(
                    moduleText,
                    $"call i32 @ha_marshal_unpack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(parameters[i])},ptr {source},ptr %m{i})",
                    id++,
                    "  ret void"
                );
            }
            // The address of the managed result slot, the last slot of the block; null for void.
            string output = result == CliType.Void ? "null" : "%m" + parameters.Length;
            // Call the target through the managed visitor. If it left an exception pending, skip the result
            // conversion and go to "done".
            moduleText.AppendLine(
                $"  call void @{name}_managed_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %storage,ptr {output})\n  %pending = call ptr @ha_exception_pending(ptr %ctx)\n  %clear = icmp eq ptr %pending,null\n  br i1 %clear,label %pack_result,label %done\npack_result:"
            );
            // Convert the managed result to the wire form.
            if (result != CliType.Void)
            {
                // Where the wire result goes: the result cell for a scalar, or the storage whose address
                // the runtime placed in the result cell for a string or struct.
                string target = "%result";
                if (ComplexMarshal(result))
                {
                    moduleText.AppendLine("  %wire_result = load ptr,ptr %result,align 8");
                    target = "%wire_result";
                }
                MarshalCheck(
                    moduleText,
                    $"call i32 @ha_marshal_pack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(result)},ptr {output},ptr {target})",
                    id++,
                    "  ret void"
                );
            }
            // Both paths end by unregistering the value block.
            moduleText.AppendLine(
                "  br label %done\ndone:\n  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)\n  ret void\n}"
            );
            // The invoke function: it takes the delegate object followed by the managed arguments %v0, %v1, ...
            var formals = new[] { "ptr %ctx", "ptr %delegate" }.Concat(
                parameters.Select((parameterType, i) => parameterType.Llvm + " %v" + i)
            );
            moduleText.AppendLine(
                $"define internal {result.Llvm} @{name}_invoke({string.Join(",", formals)}) {{\nentry:"
            );
            MarshalScopeAlloc(moduleText, storage);
            // Store the arguments into a rooted value block, the form the managed visitor reads.
            for (int i = 0; i < slotTypes.Count; i++)
                moduleText.AppendLine($"  %m{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}");
            for (int i = 0; i < parameters.Length; i++)
                moduleText.AppendLine($"  store {parameters[i].Llvm} %v{i},ptr %m{i}");
            // The failure path returns the zero value of the result type.
            string failureReturn = result == CliType.Void ? "  ret void" : $"  ret {result.Llvm} {result.Zero}";
            MarshalCheck(
                moduleText,
                $"call i32 @ha_marshal_scope_enter(ptr %ctx,ptr %scope,ptr %storage,ptr @{storage}_info)",
                0,
                failureReturn,
                false
            );
            // ha_delegate_visit checks the delegate object against the delegate type and calls the managed
            // visitor once for every entry of its invocation list, stopping at the first pending exception.
            moduleText.AppendLine(
                $"  call void @ha_delegate_visit(ptr %ctx,ptr %delegate,ptr {TypeInfo(type)},ptr @{name}_managed_visit,ptr %storage,ptr {output})\n  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)"
            );
            if (result == CliType.Void)
                moduleText.AppendLine("  ret void\n}");
            else
                moduleText.AppendLine($"  %value = load {result.Llvm},ptr {output}\n  ret {result.Llvm} %value\n}}");
        }
    }
}
