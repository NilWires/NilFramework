// Native callbacks with scalar signatures, and the delegate signature helper shared by all delegate code.
//
// C code cannot call a managed delegate as a function pointer. Managed code registers the delegate with
// NilFramework.Interop.CallbackRuntime.Register<T> and receives an integer token; C passes the token to the
// runtime function ha_callback_invoke, which calls back into generated code. This file
//   - decodes and validates delegate signatures (DelegateSignature),
//   - maps calls to the static methods of CallbackRuntime to runtime functions (CallbackIntrinsic),
//   - emits, for every delegate type whose arguments and result are all native scalars, a set of functions
//     named "ha_cb_N_*" (EmitCallbackThunks): a registration function, a "visitor" that the runtime calls with
//     the code pointer and target of each delegate in the invocation list, and an invoke function that managed
//     Invoke call sites on such delegates use as well (see DelegateIntrinsics.cs).
// Callbacks that carry strings or structs are in MarshalCallbacks.cs. The runtime side is
// runtime/src/callbacks.c and delegates.c, declared in runtime/include/nilframework_callbacks.h.
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// The delegate types with an all-scalar signature that need callback functions, each with the base name
    /// ("ha_cb_N") of its generated symbols. Filled by <see cref="CallbackName"/>.
    /// </summary>
    private readonly Dictionary<CliType, string> callbackThunks = [];

    /// <summary>
    /// Returns the result type and the parameter types of the Invoke method of a delegate type and checks
    /// that the compiler can call it: at most four parameters, each an integer, a float, an object reference
    /// or a struct that is not a ref struct, and no byref.
    /// </summary>
    private (CliType Result, CliType[] Parameters) DelegateSignature(CliType type)
    {
        if (type.Kind != TypeKind.Delegate)
            throw new CompilationException("A concrete delegate type is required");
        // A delegate type without a definition in the compiled assembly is one of the two built-in ones, told
        // apart by Token: 0 is System.Action (no parameters), any other value is the GPIO pin callback
        // (CliType.PinCallback), which takes (object sender, PinValueChangedEventArgs e). Both return void.
        if (type.Definition.IsNil)
            return (
                CliType.Void,
                type.Token == 0
                    ? []
                    :
                    [
                        CliType.Object,
                        DefinedType(
                            metadata.TypeDefinitions.Single(typeHandle =>
                                TypeName(typeHandle) == "System.Device.Gpio.PinValueChangedEventArgs"
                            )
                        ),
                    ]
            );
        // The signature of the delegate's Invoke method, decoded with the generic arguments of the
        // delegate type substituted.
        var invokeSignature = metadata
            .GetTypeDefinition(type.Definition)
            .GetMethods()
            .Select(metadata.GetMethodDefinition)
            .Single(method => metadata.GetString(method.Name) == "Invoke")
            .DecodeSignature(signatures, TypeContext(type));
        // A type the delegate machinery can store in an argument slot and pass on.
        bool Valid(CliType candidateType) =>
            candidateType.IsInteger
            || candidateType.IsFloat
            || candidateType.IsReference
            || candidateType.Kind == TypeKind.ValueType && !IsByRefLike(candidateType);
        // Four is the argument capacity of the runtime (HA_CALLBACK_ARGUMENTS).
        if (
            invokeSignature.ParameterTypes.Length > 4
            || invokeSignature.ParameterTypes.Any(parameterType => !Valid(parameterType))
            || invokeSignature.ReturnType != CliType.Void && !Valid(invokeSignature.ReturnType)
        )
            throw new CompilationException(
                "Managed delegates support at most four value/reference arguments; byref/ref-like signatures require an explicit adapter"
            );
        return (invokeSignature.ReturnType, invokeSignature.ParameterTypes.ToArray());
    }

    /// <summary>
    /// Validates a delegate type for the scalar callback path and returns the base name of the functions that
    /// <see cref="EmitCallbackThunks"/> generates for it, registering the type on first use. Every parameter
    /// and a non-void result must satisfy <see cref="NativeScalar"/>.
    /// </summary>
    private string CallbackName(CliType type)
    {
        var signature = DelegateSignature(type);
        if (
            signature.Parameters.Length > 4
            || signature.Parameters.Any(parameterType => !NativeScalar(parameterType))
            || (signature.Result != CliType.Void && !NativeScalar(signature.Result))
        )
            throw new CompilationException(
                "Native callbacks support <=4 int/uint/long/ulong/float/double arguments and a numeric/void result; reference, byref and aggregate callbacks need an explicit adapter"
            );
        if (!callbackThunks.TryGetValue(type, out var name))
            callbackThunks.Add(type, name = "ha_cb_" + callbackThunks.Count);
        return name;
    }

    /// <summary>
    /// Recognises a <c>call</c> to a static method of NilFramework.Interop.CallbackRuntime and returns the
    /// runtime or generated function that replaces it; returns null for any other call.
    /// </summary>
    /// <param name="instruction">The call instruction.</param>
    /// <param name="handle">The method token operand of the instruction.</param>
    private RuntimeIntrinsic? CallbackIntrinsic(Instruction instruction, EntityHandle handle)
    {
        if (instruction.Op != OpCodes.Call)
            return null;
        // The type arguments of the call when it names a generic method instantiation
        // (Register<T>, RegisterMarshalled<T>); empty otherwise.
        CliType[] methodTypeArguments = [];
        if (handle.Kind == HandleKind.MethodSpecification)
        {
            var spec = metadata.GetMethodSpecification((MethodSpecificationHandle)handle);
            methodTypeArguments = spec.DecodeSignature(signatures, activeMethod?.Generic).ToArray();
            handle = spec.Method;
        }
        // CallbackRuntime is recognised only as a type defined in the compiled assembly.
        if (handle.Kind != HandleKind.MethodDefinition)
            return null;
        var method = metadata.GetMethodDefinition((MethodDefinitionHandle)handle);
        if (TypeName(method.GetDeclaringType()) != "NilFramework.Interop.CallbackRuntime")
            return null;
        if ((method.Attributes & MethodAttributes.Static) == 0)
            throw new CompilationException("Callback intrinsics must be static");
        string name = metadata.GetString(method.Name);
        // Decode the signature with the method type arguments substituted, so that T reads as the delegate type.
        var signature = method.DecodeSignature(signatures, new GenericContext([], methodTypeArguments));
        // int RegisterMarshalled<T>(T handler): the call goes to the generated "ha_mcb_N_register" of the
        // delegate type (MarshalCallbacks.cs).
        if (
            name == "RegisterMarshalled"
            && methodTypeArguments.Length == 1
            && signature.ParameterTypes.SequenceEqual(methodTypeArguments)
            && signature.ReturnType == CliType.Int32
        )
            return new(MarshalCallbackName(methodTypeArguments[0]) + "_register", methodTypeArguments, CliType.Int32);
        // int Register<T>(T handler): the call goes to the generated "ha_cb_N_register" of the delegate type.
        if (
            name == "Register"
            && methodTypeArguments.Length == 1
            && signature.ParameterTypes.SequenceEqual(methodTypeArguments)
            && signature.ReturnType == CliType.Int32
        )
            return new(CallbackName(methodTypeArguments[0]) + "_register", methodTypeArguments, CliType.Int32);
        // The remaining methods are not generic and take the registration token as their only argument.
        if (methodTypeArguments.Length != 0 || !signature.ParameterTypes.SequenceEqual(new[] { CliType.Int32 }))
            throw new CompilationException("Invalid callback intrinsic signature");
        return name switch
        {
            // int Unregister(int token): releases the slot; the result is a HaCallbackStatus value.
            "Unregister" when signature.ReturnType == CliType.Int32 => new(
                "ha_callback_unregister",
                [CliType.Int32],
                CliType.Int32
            ),
            // int IsRegistered(int token): 1 when the token names a live registration, else 0.
            "IsRegistered" when signature.ReturnType == CliType.Int32 => new(
                "ha_callback_is_registered",
                [CliType.Int32],
                CliType.Int32
            ),
            // Exception TakeException(int token): returns and clears the exception that the last invocation of
            // the callback left in its slot; null when there is none, hence NullableResult.
            "TakeException" when signature.ReturnType == CliType.Exception => new(
                "ha_callback_take_exception",
                [CliType.Int32],
                CliType.Exception,
                NullableResult: true
            ),
            _ => throw new CompilationException("Unknown callback intrinsic"),
        };
    }

    /// <summary>
    /// Maps a scalar type to its HaCallbackKind value in the runtime (nilframework_callbacks.h), the code the
    /// callback signature uses for a result or an argument.
    /// </summary>
    private static int CallbackKind(CliType type) =>
        type.Kind switch
        {
            // HA_CALLBACK_VOID = 0, I32 = 1, U32 = 2, I64 = 3, U64 = 4, F32 = 5, F64 = 6.
            TypeKind.Void => 0,
            TypeKind.Int32 => 1,
            TypeKind.UInt32 => 2,
            TypeKind.Int64 => 3,
            TypeKind.UInt64 => 4,
            TypeKind.Single => 5,
            TypeKind.Double => 6,
            _ => throw new CompilationException("Unsupported native callback scalar"),
        };

    /// <summary>
    /// Emits, for every delegate type in <see cref="callbackThunks"/>, the signature constant, the
    /// registration function, the visitor and the invoke function described at the top of this file.
    /// </summary>
    private void EmitCallbackThunks(StringBuilder output)
    {
        if (callbackThunks.Count == 0)
            return;
        // %ha_callback_signature mirrors HaCallbackSignature { result kind, argument count, argument kinds[4] }.
        output.AppendLine(
            "%ha_callback_signature = type { i32, i32, [4 x i32] }\ndeclare i32 @ha_callback_register(ptr,ptr,ptr,ptr,ptr)"
        );
        foreach (var (type, name) in callbackThunks)
        {
            var (result, parameters) = DelegateSignature(type);
            // The HaCallbackKind of each parameter, padded with 0 to four entries.
            var kinds = parameters.Select(CallbackKind).Concat(Enumerable.Repeat(0, 4 - parameters.Length));
            // The signature constant that the runtime compares with the signature the C caller presents.
            output.AppendLine(
                $"@{name}_signature = private constant %ha_callback_signature {{ i32 {CallbackKind(result)}, i32 {parameters.Length}, [4 x i32] [{string.Join(", ", kinds.Select(kind => "i32 " + kind))}] }}"
            );
            // The registration function. ha_callback_register checks that the delegate has exactly this type,
            // keeps it alive through a strong handle in a callback slot and returns the slot token; on error
            // it raises a managed exception and returns 0.
            output.AppendLine(
                $"define internal i32 @{name}_register(ptr %ctx,ptr %delegate) {{\nentry:\n  %token = call i32 @ha_callback_register(ptr %ctx,ptr %delegate,ptr {TypeInfo(type)},ptr @{name}_signature,ptr @{name}_visit)\n  ret i32 %token\n}}"
            );
            // The visitor (HaCallbackVisitor). The runtime calls it once per delegate in the invocation list
            // with that delegate's code pointer (%method), receiver (%target) and static flag. %args is an
            // array of 8-byte HaCallbackValue cells and %result is one such cell.
            output.AppendLine(
                $"define internal void @{name}_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) noinline {{\nentry:"
            );
            // Load argument i from cell i with its own scalar type.
            for (int i = 0; i < parameters.Length; i++)
                output.AppendLine(
                    $"  %p{i} = getelementptr i64,ptr %args,i32 {i}\n  %a{i} = load {parameters[i].Llvm},ptr %p{i},align 8"
                );
            // A static target is called with (ctx, arguments), an instance target with (ctx, target, arguments).
            output.AppendLine(
                "  %is_static = icmp ne i32 %static,0\n  br i1 %is_static,label %static_call,label %instance_call"
            );
            // Emit the block "static_call" and then the block "instance_call"; each calls through the code
            // pointer with the managed calling convention and stores a non-void result into the result cell.
            foreach (bool isStatic in new[] { true, false })
            {
                string label = isStatic ? "static" : "instance";
                var args = new List<string> { "ptr %ctx" };
                if (!isStatic)
                    args.Add("ptr %target");
                args.AddRange(parameters.Select((parameterType, i) => parameterType.Llvm + " %a" + i));
                output.AppendLine(
                    $"{label}_call:\n  {(result == CliType.Void ? "" : "%" + label + "_result = ")}call {result.Llvm} %method({string.Join(", ", args)})"
                );
                if (result != CliType.Void)
                    output.AppendLine($"  store {result.Llvm} %{label}_result,ptr %result,align 8");
                output.AppendLine("  ret void");
            }
            output.AppendLine("}");
            // The invoke function, called by managed code for delegate.Invoke(...) on this delegate type. It
            // builds the same cell array on the stack (four argument cells and a zeroed result cell) and lets
            // ha_delegate_visit run the visitor over the invocation list.
            var formals = new[] { "ptr %ctx", "ptr %delegate" }.Concat(
                parameters.Select((parameterType, i) => parameterType.Llvm + " %v" + i)
            );
            output.AppendLine(
                $"define internal {result.Llvm} @{name}_invoke({string.Join(", ", formals)}) {{\nentry:\n  %args = alloca [4 x i64],align 8\n  %result = alloca i64,align 8\n  store i64 0,ptr %result,align 8"
            );
            for (int i = 0; i < parameters.Length; i++)
                output.AppendLine(
                    $"  %p{i} = getelementptr [4 x i64],ptr %args,i32 0,i32 {i}\n  store {parameters[i].Llvm} %v{i},ptr %p{i},align 8"
                );
            output.AppendLine(
                $"  call void @ha_delegate_visit(ptr %ctx,ptr %delegate,ptr {TypeInfo(type)},ptr @{name}_visit,ptr %args,ptr %result)"
            );
            // With several delegates in the list the result cell holds the value of the last one called.
            if (result == CliType.Void)
                output.AppendLine("  ret void\n}");
            else
                output.AppendLine($"  %value = load {result.Llvm},ptr %result,align 8\n  ret {result.Llvm} %value\n}}");
        }
    }
}
