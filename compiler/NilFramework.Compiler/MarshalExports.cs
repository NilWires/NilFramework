// Native exports: static C# methods marked [NativeExport("c_name")] that C code can call by that name.
//
// DiscoverMarshalExports runs right after the entry method is discovered, before method bodies are verified,
// and makes each marked method a root of the program. EmitMarshalExports then defines, for each, a C-callable
// function with the wire signature of the marshalling contract (see Marshalling.cs): it takes a marshal frame,
// converts the wire arguments to managed values, calls the managed method, converts the result back and
// returns a status code. A managed exception does not unwind into C; it stays pending in the context and the
// function returns a failure status. The prototypes of these functions are written to the interop header by
// InteropHeader in Marshalling.cs.
using System.Reflection;
using System.Reflection.Metadata;
using System.Text;
using System.Text.RegularExpressions;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Scans every method of the assembly for NilFramework.Interop.NativeExportAttribute, validates the export
    /// name and the method signature, discovers the method (so that it is compiled although no managed code
    /// may call it) and records it in <see cref="marshalExports"/>.
    /// </summary>
    private void DiscoverMarshalExports()
    {
        foreach (var handle in metadata.MethodDefinitions)
        foreach (var attribute in metadata.GetMethodDefinition(handle).GetCustomAttributes())
        {
            var customAttribute = metadata.GetCustomAttribute(attribute);
            // Skip every attribute that is not NativeExportAttribute. As for NativeMarshalling, the attribute
            // is recognised only when its constructor is a method definition of the compiled assembly.
            if (
                customAttribute.Constructor.Kind != HandleKind.MethodDefinition
                || TypeName(
                    metadata.GetMethodDefinition((MethodDefinitionHandle)customAttribute.Constructor).GetDeclaringType()
                ) != "NilFramework.Interop.NativeExportAttribute"
            )
                continue;
            // objects is set when the compiler runs in the managed profile (heap objects, strings, exceptions).
            if (!objects)
                throw new CompilationException("NativeExport requires the managed profile");
            // Decode the attribute value blob (ECMA-335 II.23.3): the prolog 0x0001, the fixed arguments (here
            // one string, the export name), then the count of named arguments.
            var blob = metadata.GetBlobReader(customAttribute.Value);
            if (blob.ReadUInt16() != 1)
                throw new CompilationException("Invalid NativeExport metadata");
            string? exportName = blob.ReadSerializedString();
            // The name must be a C identifier, must not use the "ha_" prefix of runtime and generated symbols,
            // and must not repeat an earlier export. The blob must end after a zero named-argument count.
            if (
                exportName == null
                || !Regex.IsMatch(exportName, "^[A-Za-z_][A-Za-z0-9_]*$")
                || exportName.StartsWith("ha_")
                || blob.ReadUInt16() != 0
                || blob.RemainingBytes != 0
                || marshalExports.Values.Contains(exportName)
            )
                throw new CompilationException("NativeExport requires one unique non-reserved C identifier");
            // Make the method a root: Discover adds it to the set of methods to verify and emit.
            var method = Discover(handle);
            // No parameter (or return value row) may carry MarshalAs or [In]/[Out]; the contract defines the
            // conversion by type alone.
            if (
                metadata
                    .GetMethodDefinition(handle)
                    .GetParameters()
                    .Select(metadata.GetParameter)
                    .Any(parameter =>
                        !parameter.GetMarshallingDescriptor().IsNil
                        || (parameter.Attributes & (ParameterAttributes.In | ParameterAttributes.Out)) != 0
                    )
            )
                throw new CompilationException(
                    "NativeExport uses value arguments without MarshalAs/In/Out annotations"
                );
            // The exported method must have a managed body (not be a DllImport itself), be static, and use only
            // by-value scalars, strings and structs. A byref argument fails MarshalArgument.
            if (
                method.Native
                || !method.IsStatic
                || method.Arguments.Any(argumentType => !MarshalArgument(argumentType))
                || (method.Signature.ReturnType != CliType.Void && !MarshalArgument(method.Signature.ReturnType))
            )
                throw new CompilationException(
                    "NativeExport supports static methods with value numeric/string/struct parameters and numeric/string/struct/void results; byrefs need an adapter"
                );
            // Validate and register the structs of the signature for descriptor and header generation.
            foreach (var signatureType in method.Arguments.Append(method.Signature.ReturnType))
                RememberMarshalType(signatureType);
            marshalExports.Add(method.Identity, exportName);
        }
        // An export defines a C symbol and a DllImport declares one, so the two may not share a name. The check
        // covers the imports among the methods discovered up to this point.
        if (methods.Values.Any(method => method.Native && marshalExports.Values.Contains(method.Symbol)))
            throw new CompilationException(
                "Native import and export symbols must be distinct; use a C bridge or managed direct call"
            );
    }

    /// <summary>
    /// Emits the C-callable entry function of every export. The function returns an i32 HaMarshalStatus:
    /// 0 on success, 1 (HA_MARSHAL_ARGUMENT) when the call is not allowed or the result pointer is null, 4
    /// (HA_MARSHAL_NATIVE) for every failure after that, including a managed exception, which is left pending
    /// in the context.
    /// </summary>
    private void EmitMarshalExports(StringBuilder output)
    {
        foreach (var (identity, exportName) in marshalExports)
        {
            var method = methods[identity];
            var result = method.Signature.ReturnType;
            // The managed type of every slot of the value block: the arguments, then the result if any.
            var slotTypes = method.Arguments.ToList();
            if (result != CliType.Void)
                slotTypes.Add(result);
            string storage = EmitMarshalStorage(output, "ha_export_" + exportName, slotTypes);
            // The parameters of the C entry: the caller's marshal frame, each argument (a pointer to
            // the wire value for a string or struct, the scalar itself otherwise) and a pointer that receives
            // the wire form of the result.
            var formals = new List<string> { "ptr %frame" };
            formals.AddRange(
                method.Arguments.Select(
                    (argumentType, i) => (ComplexMarshal(argumentType) ? "ptr" : argumentType.Llvm) + " %a" + i
                )
            );
            if (result != CliType.Void)
                formals.Add("ptr %native_result");
            // Function head and entry checks:
            //   - ha_marshal_export_allowed checks that the frame is initialized and that the callback registry
            //     guard accepts a call into managed code from the current execution context; if not, return 1.
            //   - %ctx is loaded from member 0 (context) of the frame.
            //   - a managed exception that is already pending refuses the call with status 4.
            output.AppendLine(
                $"define i32 @{exportName}({string.Join(",", formals)}) noinline {{\nentry:\n  %export_allowed = call i32 @ha_marshal_export_allowed(ptr %frame)\n  %can_enter = icmp ne i32 %export_allowed,0\n  br i1 %can_enter,label %allowed,label %rejected\nrejected:\n  ret i32 1\nallowed:\n  %context_address = getelementptr %ha_marshal_frame,ptr %frame,i32 0,i32 0\n  %ctx = load ptr,ptr %context_address\n  %incoming = call ptr @ha_exception_pending(ptr %ctx)\n  %clear = icmp eq ptr %incoming,null\n  br i1 %clear,label %begin,label %pending\npending:\n  ret i32 4\nbegin:"
            );
            // A null result pointer is refused with status 1 before anything is changed.
            if (result != CliType.Void)
                output.AppendLine(
                    "  %valid_result = icmp ne ptr %native_result,null\n  br i1 %valid_result,label %storage_begin,label %rejected\nstorage_begin:"
                );
            // %checkpoint remembers member 3 (used) of the frame, the allocation mark to roll back to on
            // failure. Member 4 (active) counts the exports and callbacks currently running on the frame; it is
            // incremented here and decremented by ha_marshal_export_end.
            output.AppendLine(
                "  %used_address = getelementptr %ha_marshal_frame,ptr %frame,i32 0,i32 3\n  %checkpoint = load i32,ptr %used_address\n  %active_address = getelementptr %ha_marshal_frame,ptr %frame,i32 0,i32 4\n  %active = load i32,ptr %active_address\n  %active_next = add i32 %active,1\n  store i32 %active_next,ptr %active_address"
            );
            // The end of every failure path from here on. ha_marshal_export_end with a non-zero status
            // resets the frame to the checkpoint and decrements the active count; the entry returns 4.
            string failure = "  call void @ha_marshal_export_end(ptr %frame,i32 %checkpoint,i32 4)\n  ret i32 4";
            MarshalScopeAlloc(output, storage);
            // %m{i}: the address of slot i in the managed value block.
            for (int i = 0; i < slotTypes.Count; i++)
                output.AppendLine($"  %m{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}");
            // Numbers the checked steps of this function (see MarshalCheck).
            int id = 0;
            // Register the value block as a garbage collection root.
            MarshalCheck(
                output,
                $"call i32 @ha_marshal_scope_enter(ptr %ctx,ptr %scope,ptr %storage,ptr @{storage}_info)",
                id++,
                failure,
                false
            );
            // The result pointer must point into the memory already allocated from the frame and be aligned
            // for the wire type of the result.
            if (result != CliType.Void)
                MarshalCheck(
                    output,
                    $"call i32 @ha_marshal_export_storage(ptr %frame,ptr @{MarshalTypeInfo(result)},ptr %native_result)",
                    id++,
                    failure
                );
            // Validate every string and struct argument before any conversion: the wire value and the bytes of
            // every string in it must lie inside the frame, be aligned, and not overlap the result storage.
            for (int i = 0; i < method.Arguments.Length; i++)
                if (ComplexMarshal(slotTypes[i]))
                {
                    // The address and the size of the result storage that an argument must
                    // not overlap; null and 0 when the method returns nothing.
                    string forbidden = result == CliType.Void ? "null" : "%native_result";
                    string bytes =
                        result == CliType.Void
                            ? "0"
                            : $"ptrtoint (ptr getelementptr ({WireType(result)},ptr null,i32 1) to i32)";
                    MarshalCheck(
                        output,
                        $"call i32 @ha_marshal_validate(ptr %frame,ptr @{MarshalTypeInfo(slotTypes[i])},ptr %a{i},ptr {forbidden},i32 {bytes})",
                        id++,
                        failure
                    );
                }
            // Fill the managed value block: strings and structs are converted from the wire form (a string
            // becomes a managed string object), scalars are stored as they are.
            for (int i = 0; i < method.Arguments.Length; i++)
            {
                if (ComplexMarshal(slotTypes[i]))
                    MarshalCheck(
                        output,
                        $"call i32 @ha_marshal_unpack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(slotTypes[i])},ptr %a{i},ptr %m{i})",
                        id++,
                        failure
                    );
                else
                    output.AppendLine($"  store {slotTypes[i].Llvm} %a{i},ptr %m{i}");
            }
            // The arguments of the managed call: the context, then every value loaded from the block.
            var actual = new List<string> { "ptr %ctx" };
            for (int i = 0; i < method.Arguments.Length; i++)
            {
                output.AppendLine($"  %v{i} = load {slotTypes[i].Llvm},ptr %m{i}");
                actual.Add(slotTypes[i].Llvm + " %v" + i);
            }
            // An exception handling boundary stops the handler search of an exception thrown inside the call
            // at this point: the search does not continue into the frames of the managed code that called
            // into C before this export (ha_eh_boundary_enter sets the context's eh_stop to the current frame).
            output.AppendLine(
                "  %boundary = alloca %ha_eh_boundary\n  call void @ha_eh_boundary_enter(ptr %ctx,ptr %boundary)"
            );
            output.AppendLine(
                $"  {(result == CliType.Void ? "" : "%value = ")}call {result.Llvm} @{method.Symbol}({string.Join(",", actual)})\n  call void @ha_eh_boundary_leave(ptr %ctx,ptr %boundary)"
            );
            // Keep the managed result in the rooted block while it is converted.
            if (result != CliType.Void)
                output.AppendLine($"  store {result.Llvm} %value,ptr %m{method.Arguments.Length}");
            // If the method left an exception pending, take the "exceptional" path: ha_exception_restore keeps
            // the exception pending and clears the recorded handler-search state, then the scope is left, the
            // frame is rolled back and the entry returns 4. Otherwise continue at "pack".
            output.AppendLine(
                "  %exception = call ptr @ha_exception_pending(ptr %ctx)\n  %success = icmp eq ptr %exception,null\n  br i1 %success,label %pack,label %exceptional\nexceptional:\n  call void @ha_exception_restore(ptr %ctx,ptr %exception)\n  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)\n  call void @ha_marshal_export_end(ptr %frame,i32 %checkpoint,i32 4)\n  ret i32 4\npack:"
            );
            // Convert the result into a local wire value first and copy it to the caller's storage only when
            // the conversion succeeded.
            if (result != CliType.Void)
            {
                output.AppendLine(
                    $"  %wire = alloca {WireType(result)},align 8\n  store {WireType(result)} zeroinitializer,ptr %wire"
                );
                MarshalCheck(
                    output,
                    $"call i32 @ha_marshal_pack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(result)},ptr %m{method.Arguments.Length},ptr %wire)",
                    id++,
                    failure
                );
                output.AppendLine(
                    $"  %copied = load {WireType(result)},ptr %wire\n  store {WireType(result)} %copied,ptr %native_result,align 1"
                );
            }
            // Success: unregister the value block and end the export with status 0, which keeps the frame
            // allocations (the bytes of a returned string live there) and decrements the active count.
            output.AppendLine(
                "  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)\n  call void @ha_marshal_export_end(ptr %frame,i32 %checkpoint,i32 0)\n  ret i32 0\n}"
            );
        }
    }
}
