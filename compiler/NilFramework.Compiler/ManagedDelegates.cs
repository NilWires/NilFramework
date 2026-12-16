// Invocation of delegates whose signature the fixed runtime entry points cannot serve.
//
// The runtime's ha_delegate_invoke0/1/2 call only targets that return void and take up to two object
// references. For every other delegate type that managed code invokes (a result, structs, numbers, more
// arguments, or a generic instantiation; see the routing in DelegateIntrinsics.cs) this file generates two
// functions, typed for that signature:
//   @N_invoke(ctx, delegate, args...)  called at the Invoke call site. It stores the arguments in a stack block
//                                      registered with the garbage collector and asks the runtime
//                                      (ha_delegate_visit) to walk the delegate's invocation list;
//   @N_visit(ctx, method, target, is_static, args, result)  called by the runtime for every entry of the list.
//                                      It loads the arguments from the block and calls the target's code
//                                      pointer with the right LLVM types.
// The file also emits the helpers through which Object.Equals and Object.GetHashCode act on delegate objects.
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// The delegate types that need generated invoke functions, each with the base name
    /// ("ha_managed_delegate_N") of its symbols. Filled by <see cref="ManagedDelegateName"/>.
    /// </summary>
    private readonly Dictionary<CliType, string> managedDelegates = [];

    /// <summary>
    /// The symbol of the %ha_type_info descriptor of a delegate type declared in the compiled assembly:
    /// the metadata row of the type definition and, for a generic instantiation, the Token that distinguishes
    /// the instantiation.
    /// </summary>
    private static string DelegateDescriptor(CliType type) =>
        "ha_delegate_"
        + MetadataTokens.GetRowNumber(type.Definition)
        + (type.GenericArguments == null ? "" : "_g" + type.Token)
        + "_info";

    /// <summary>
    /// Registers a delegate type for generated invocation and returns the base name of its functions. As a
    /// side effect it requests everything those functions refer to: the array types and struct layouts of the
    /// signature, and the type test function of the delegate type.
    /// </summary>
    private string ManagedDelegateName(CliType type)
    {
        var signature = DelegateSignature(type);
        foreach (var argument in signature.Parameters.Append(signature.Result))
        {
            RememberArrayTypes(argument);
            // Layout computes and caches the field layout of a struct so that its LLVM type gets emitted.
            if (argument.Kind == TypeKind.ValueType)
                Layout(argument);
        }
        // The invoke function calls the generated "ha_is_..." test of this delegate type; adding the type here
        // makes EmitInterfaceTests (TypeTests.cs) emit that test.
        interfaceTests.Add(type);
        if (!managedDelegates.TryGetValue(type, out var name))
            managedDelegates.Add(type, name = "ha_managed_delegate_" + managedDelegates.Count);
        return name;
    }

    /// <summary>
    /// Emits the delegate equality and hash helpers (only when the program uses object equality) and the
    /// visit and invoke functions of every type in <see cref="managedDelegates"/>.
    /// </summary>
    private void EmitManagedDelegates(StringBuilder output)
    {
        if (needsObjectEquality)
        {
            // ha_delegate_object_equals(ctx, left, right), called from the object equality dispatch in
            // ObjectEquality.cs: the result is 0 unless right has exactly the type of left (the type pointer
            // is the first word of an object); then the runtime compares the two invocation lists.
            output.AppendLine(
                "define private i32 @ha_delegate_object_equals(ptr %ctx,ptr %left,ptr %right) {\nentry:\n  %type = load ptr,ptr %left\n  %match = call i32 @ha_object_type_equals(ptr %right,ptr %type)\n  %same_type = icmp ne i32 %match,0\n  br i1 %same_type,label %compare,label %different\ndifferent:\n  ret i32 0\ncompare:\n  %equal = call i32 @ha_delegate_equal(ptr %ctx,ptr %left,ptr %right)\n  ret i32 %equal\n}"
            );
            // ha_delegate_hash_visit is a visitor that folds one invocation list entry into the running hash at
            // %result: it XORs the code pointer with the target pointer as integers ...
            output.AppendLine(
                $"define private void @ha_delegate_hash_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) {{\nentry:\n  %method_bits = ptrtoint ptr %method to {SizeType}\n  %target_bits = ptrtoint ptr %target to {SizeType}\n  %bits = xor {SizeType} %method_bits,%target_bits"
            );
            // ... on a 64-bit target folds the high half into the low half to get 32 bits ...
            if (pointerBits == 64)
                output.AppendLine(
                    "  %high = lshr i64 %bits,32\n  %folded = xor i64 %bits,%high\n  %part = trunc i64 %folded to i32"
                );
            // The name of the 32-bit value that this entry contributes.
            string part = pointerBits == 64 ? "%part" : "%bits";
            // ... and stores hash = (previous hash * 31) XOR part. ha_delegate_hash(ctx, delegate) starts from 17
            // and runs the visitor over the invocation list of the delegate.
            output.AppendLine(
                $"  %previous = load i32,ptr %result\n  %mixed = mul i32 %previous,31\n  %hash = xor i32 %mixed,{part}\n  store i32 %hash,ptr %result\n  ret void\n}}\ndefine private i32 @ha_delegate_hash(ptr %ctx,ptr %delegate) {{\nentry:\n  %result = alloca i32,align 4\n  store i32 17,ptr %result\n  %type = load ptr,ptr %delegate\n  call void @ha_delegate_visit(ptr %ctx,ptr %delegate,ptr %type,ptr @ha_delegate_hash_visit,ptr null,ptr %result)\n  %hash = load i32,ptr %result\n  ret i32 %hash\n}}"
            );
        }
        foreach (var (type, name) in managedDelegates)
        {
            var (result, parameters) = DelegateSignature(type);
            // The slots of the argument block: one per parameter, then one for the result if any.
            var slotTypes = parameters.ToList();
            if (result != CliType.Void)
                slotTypes.Add(result);
            // EmitMarshalStorage (Marshalling.cs) emits the block type and the descriptor that tells the
            // garbage collector where the block holds object references. No marshalling is involved here.
            string storage = EmitMarshalStorage(output, name, slotTypes);
            // Where the visitor stores the result: the result slot of the block, or null for void.
            string destination = result == CliType.Void ? "null" : "%result_slot";
            // The visitor, called by ha_delegate_visit for every entry of the invocation list with the entry's
            // code pointer, target object and static flag.
            output.AppendLine(
                $"define internal void @{name}_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) noinline {{\nentry:"
            );
            // Load every argument from its slot of the block.
            for (int i = 0; i < parameters.Length; i++)
                output.AppendLine(
                    $"  %p{i} = getelementptr %{storage},ptr %args,i32 0,i32 {i}\n  %a{i} = load {parameters[i].Llvm},ptr %p{i}"
                );
            // A static target is called with (ctx, arguments), an instance target with (ctx, target, arguments).
            output.AppendLine(
                "  %is_static = icmp ne i32 %static,0\n  br i1 %is_static,label %static_call,label %instance_call"
            );
            // Emit the block "static_call" and then the block "instance_call"; each stores a non-void result
            // through %result.
            foreach (bool isStatic in new[] { true, false })
            {
                string label = isStatic ? "static" : "instance";
                var arguments = new List<string> { "ptr %ctx" };
                if (!isStatic)
                    arguments.Add("ptr %target");
                arguments.AddRange(parameters.Select((parameterType, i) => parameterType.Llvm + " %a" + i));
                output.AppendLine(
                    $"{label}_call:\n  {(result == CliType.Void ? "" : "%" + label + "_result = ")}call {result.Llvm} %method({string.Join(",", arguments)})"
                );
                if (result != CliType.Void)
                    output.AppendLine($"  store {result.Llvm} %{label}_result,ptr %result");
                output.AppendLine("  ret void");
            }
            output.AppendLine("}");
            // The invoke function: the delegate object followed by the Invoke arguments %v0, %v1, ...
            var formals = new[] { "ptr %ctx", "ptr %delegate" }.Concat(
                parameters.Select((parameterType, i) => parameterType.Llvm + " %v" + i)
            );
            // The failure paths return the zero value of the result type.
            string failureReturn = result == CliType.Void ? "  ret void" : $"  ret {result.Llvm} {result.Zero}";
            // Entry block: allocate and zero the argument block (%storage), a root frame (%frame) and a value
            // root node (%root).
            output.AppendLine(
                $"define internal {result.Llvm} @{name}_invoke({string.Join(",", formals)}) {{\nentry:\n  %storage = alloca %{storage},align 8\n  store %{storage} zeroinitializer,ptr %storage\n  %frame = alloca %ha_root_frame,align 8\n  store %ha_root_frame zeroinitializer,ptr %frame\n  %root = alloca %ha_value_root,align 8\n  store %ha_value_root zeroinitializer,ptr %root"
            );
            // Copy the arguments into the block.
            for (int i = 0; i < parameters.Length; i++)
                output.AppendLine(
                    $"  %p{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}\n  store {parameters[i].Llvm} %v{i},ptr %p{i}"
                );
            if (result != CliType.Void)
                output.AppendLine(
                    $"  %result_slot = getelementptr %{storage},ptr %storage,i32 0,i32 {parameters.Length}"
                );
            // The rest of the function, in order:
            //   - test that %delegate is an object assignable to this delegate type (the generated test returns
            //     0 for null as well); otherwise raise exception kind 6 (ArgumentException) and return;
            //   - "push": push an empty root frame with ha_roots_push;
            //   - "value_root": register the argument block under that frame with ha_value_root_push, so the
            //     collector scans the references in it while targets run;
            //   - a failure of either step raises the exception for the runtime status
            //     (ha_exception_raise_status) and returns, popping the frame if it was pushed;
            //   - "invoke": load the exact type of the delegate object from its header and let ha_delegate_visit
            //     call the visitor for every entry of the invocation list; then pop the root frame.
            output.AppendLine(
                $"  %valid = call i32 @{InterfaceTestSymbol(type)}(ptr %delegate)\n  %compatible = icmp ne i32 %valid,0\n  br i1 %compatible,label %push,label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx,i32 6)\n{failureReturn}\npush:\n  %push_status = call i32 @ha_roots_push(ptr %ctx,ptr %frame,ptr null,{SizeType} 0)\n  %pushed = icmp eq i32 %push_status,0\n  br i1 %pushed,label %value_root,label %push_failed\npush_failed:\n  call void @ha_exception_raise_status(ptr %ctx,i32 %push_status)\n{failureReturn}\nvalue_root:\n  %root_status = call i32 @ha_value_root_push(ptr %ctx,ptr %root,ptr %frame,ptr %storage,ptr @{storage}_info)\n  %rooted = icmp eq i32 %root_status,0\n  br i1 %rooted,label %invoke,label %root_failed\nroot_failed:\n  call i32 @ha_roots_pop(ptr %ctx,ptr %frame)\n  call void @ha_exception_raise_status(ptr %ctx,i32 %root_status)\n{failureReturn}\ninvoke:\n  %actual = load ptr,ptr %delegate\n  call void @ha_delegate_visit(ptr %ctx,ptr %delegate,ptr %actual,ptr @{name}_visit,ptr %storage,ptr {destination})\n  call i32 @ha_roots_pop(ptr %ctx,ptr %frame)"
            );
            // The result slot holds what the last target called stored, or zero when none stored anything.
            if (result == CliType.Void)
                output.AppendLine("  ret void\n}");
            else
                output.AppendLine($"  %value = load {result.Llvm},ptr %result_slot\n  ret {result.Llvm} %value\n}}");
        }
    }
}
