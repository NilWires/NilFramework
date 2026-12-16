// Garbage collector intrinsics: the static methods of the class System.GcRuntime.
//
// The class is recognised only when it is defined in the compiled assembly. Calls of its methods are replaced
// and do not execute the IL bodies of those methods: a call to GcRuntime.Collect() becomes a call of the
// runtime function ha_collect, and a call to GcRuntime.FreeBytes() is expanded inline into a call of
// ha_heap_stats and a read of one field of the statistics it fills in. GcIntrinsic is consulted by the
// intrinsic lookup in Sequences.cs; EmitGcIntrinsic is called by the emitter (LlvmEmitter.cs).
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Tells whether a method calls GcRuntime.FreeBytes. The emitter then reserves the statistics buffer
    /// <c>%gc_heap_stats</c> once in the entry block of the method.
    /// </summary>
    private bool NeedsGcStats(MethodModel method) =>
        method.Instructions.Any(instruction =>
            instruction.Op == OpCodes.Call
            && GcIntrinsic(instruction, MetadataTokens.EntityHandle(instruction.Operand))?.Special == "gc_free"
        );

    /// <summary>
    /// Recognises a <c>call</c> to a method of System.GcRuntime and returns its implementation; returns null
    /// for any other call. Throws when the call names a method of the class that is not supported or has an
    /// unexpected signature.
    /// </summary>
    /// <param name="instruction">The call instruction.</param>
    /// <param name="handle">The method token operand of the instruction.</param>
    private RuntimeIntrinsic? GcIntrinsic(Instruction instruction, EntityHandle handle)
    {
        if (instruction.Op != OpCodes.Call || handle.Kind != HandleKind.MethodDefinition)
            return null;
        var method = metadata.GetMethodDefinition((MethodDefinitionHandle)handle);
        if (TypeName(method.GetDeclaringType()) != "System.GcRuntime")
            return null;
        var signature = method.DecodeSignature(signatures, null);
        // Every supported method is static, not generic and takes no parameters.
        if (
            (method.Attributes & MethodAttributes.Static) == 0
            || method.GetGenericParameters().Count != 0
            || signature.ParameterTypes.Length != 0
        )
            throw new CompilationException("Invalid GC intrinsic signature");
        return metadata.GetString(method.Name) switch
        {
            // int Collect(): runs a collection; the result is the runtime's HaStatus code.
            // uint FreeBytes(): has no runtime function of its own (empty name); the Special "gc_free" makes
            // the emitter call EmitGcIntrinsic.
            "Collect" when signature.ReturnType == CliType.Int32 => new("ha_collect", [], CliType.Int32),
            "FreeBytes" when signature.ReturnType == CliType.UInt32 => new("", [], CliType.UInt32, Special: "gc_free"),
            _ => throw new CompilationException("Unknown GC intrinsic"),
        };
    }

    /// <summary>
    /// Emits the inline code of GcRuntime.FreeBytes: the number of free payload bytes of the managed heap as an
    /// unsigned 32-bit value.
    /// </summary>
    /// <param name="intrinsic">The intrinsic being emitted.</param>
    /// <param name="line">Appends one LLVM instruction to the current block.</param>
    /// <param name="fresh">Returns an unused LLVM value name, with its leading '%'.</param>
    /// <param name="label">Starts a block with the given label.</param>
    /// <param name="failure">
    /// Returns the label of a block that raises the exception of the given kind at the current instruction.
    /// </param>
    /// <returns>
    /// The name of the i32 result value, or null when <paramref name="intrinsic"/> is not FreeBytes and
    /// nothing was emitted.
    /// </returns>
    private string? EmitGcIntrinsic(
        RuntimeIntrinsic intrinsic,
        Action<string> line,
        Func<string> fresh,
        Action<string> label,
        Func<int, string> failure
    )
    {
        if (intrinsic.Special != "gc_free")
            return null;
        // ABI-5 HaHeapStats is nine size_t fields; storage is reserved once in
        // the method prologue, never dynamically inside a managed loop.
        // The label of the block that continues after a successful call reuses a fresh value name
        // without its '%'.
        string status = fresh(),
            ok = fresh(),
            ready = "gc_stats_" + fresh()[1..],
            address = fresh(),
            bytes = fresh();
        // Fill the buffer. A non-zero status raises exception kind 12 (InvalidOperationException).
        line($"{status} = call i32 @ha_heap_stats(ptr %ctx,ptr %gc_heap_stats)");
        line($"{ok} = icmp eq i32 {status},0");
        line($"br i1 {ok},label %{ready},label %{failure(12)}");
        label(ready);
        // Field 3 of HaHeapStats is free_payload_bytes, a size_t.
        line($"{address} = getelementptr [9 x {SizeType}],ptr %gc_heap_stats,i32 0,i32 3");
        line($"{bytes} = load {SizeType},ptr {address},align {pointerBits / 8}");
        // With 32-bit pointers the value already has the result type.
        if (pointerBits == 32)
            return bytes;
        // With 64-bit pointers, clamp the value to 4294967295 (uint.MaxValue) and truncate it to 32 bits.
        string large = fresh(),
            bounded = fresh(),
            result = fresh();
        line($"{large} = icmp ugt i64 {bytes},4294967295");
        line($"{bounded} = select i1 {large},i64 4294967295,i64 {bytes}");
        line($"{result} = trunc i64 {bounded} to i32");
        return result;
    }
}
