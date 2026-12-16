// Type checks on stores into arrays of references.
//
// Arrays of reference types are covariant: a string[] can be passed where an object[] is expected. A store through
// the object[] reference must therefore check at run time that the value fits the real element type, and taking
// the address of an element (ldelema) must check that the array has exactly the static type. Both failures throw
// ArrayTypeMismatchException.
//
// This file decides whether the program needs these checks (PrepareArraySafety) and emits two functions:
//   ha_array_mismatch(ctx)                  creates and throws the exception;
//   ha_array_store_check(ctx, array, value) called by the emitter before every store of a reference element.
// The emitter (LlvmEmitter.cs) calls both; the Array.Copy dispatcher (ArrayCopy.cs) calls ha_array_mismatch.
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>True when the two functions of this file have to be emitted.</summary>
    private bool arraySafety;

    /// <summary>
    /// The class System.ArrayTypeMismatchException when the assembly defines it; null otherwise, in which case
    /// a descriptor for the exception is synthesized.
    /// </summary>
    private CliType? arrayMismatchType;

    /// <summary>The message of the thrown exception.</summary>
    private const string ArrayMismatchMessage = "Attempted to access an element as a type incompatible with the array.";

    /// <summary>
    /// Registers an array type in <see cref="arrays"/>, together with the array types nested in its element
    /// type (for <c>int[][]</c> also <c>int[]</c>). A managed pointer is looked through; other types are ignored.
    /// </summary>
    private void RememberArrayTypes(CliType type)
    {
        if (type.IsByRef)
        {
            RememberArrayTypes(type.Element!);
            return;
        }
        if (type.Kind != TypeKind.Array)
            return;
        if (!arrays.ContainsKey(type))
            arrays.Add(type, "ha_array_" + arrays.Count);
        RememberArrayTypes(type.Element!);
    }

    /// <summary>
    /// Registers the array types that occur in method signatures and locals, determines whether the program
    /// needs array store checks, and prepares what the check functions refer to. Called from the discovery
    /// loop of the compilation after each round of verification, so it has to tolerate repeated calls.
    /// </summary>
    private void PrepareArraySafety()
    {
        // The generated Array.Copy dispatcher calls ha_array_mismatch, so it alone makes the functions needed.
        arraySafety = managedArrayCopy;
        foreach (var method in methods.Values)
        {
            // Register the array types that appear in the signature and the locals, so that a type which is
            // only passed around, never created with newarr in reachable code, has a descriptor too.
            foreach (var type in method.Arguments.Concat(method.Locals).Append(method.Signature.ReturnType))
                RememberArrayTypes(type);
            // TokenType resolves generic parameters through activeMethod, so set it for the scan and
            // restore it afterwards.
            var previous = activeMethod;
            activeMethod = method;
            try
            {
                // The instructions that need a check: stelem.ref, and stelem or ldelema with a reference
                // element type.
                if (
                    method.Instructions.Any(instruction =>
                        instruction.Op == OpCodes.Stelem_Ref
                        || (instruction.Op == OpCodes.Stelem || instruction.Op == OpCodes.Ldelema)
                            && TokenType(instruction).IsReference
                    )
                )
                    arraySafety = true;
            }
            finally
            {
                activeMethod = previous;
            }
        }
        if (!arraySafety)
            return;
        // Use the assembly's own System.ArrayTypeMismatchException class when there is one. It has to derive
        // from SystemException, and its layout is computed so that its descriptor is emitted.
        foreach (var handle in metadata.TypeDefinitions)
        {
            var typeDefinition = metadata.GetTypeDefinition(handle);
            if (
                metadata.GetString(typeDefinition.Namespace) == "System"
                && metadata.GetString(typeDefinition.Name) == "ArrayTypeMismatchException"
            )
            {
                arrayMismatchType = DefinedType(handle);
                if (!Accepts(ExceptionTypes.Resolve("SystemException")!, arrayMismatchType))
                    throw new CompilationException(
                        "ArrayTypeMismatchException profile contract must derive from SystemException"
                    );
                Layout(arrayMismatchType);
                break;
            }
        }
        RememberLiteral(ArrayMismatchMessage);
        // The store check tests the stored value against the element type of every reference array. Make sure
        // the means of that test exists: a generated test function for the types InterfaceTest names
        // (interfaces, arrays, delegates and some built-in base types; TypeTests.cs), otherwise the descriptor
        // of the class, which ha_object_is compares against.
        foreach (var array in arrays.Keys.ToArray())
        {
            var element = array.Element!;
            if (!element.IsReference)
                continue;
            if (InterfaceTest(element))
                interfaceTests.Add(element);
            else if (!element.Definition.IsNil)
                Layout(element);
        }
    }

    /// <summary>Emits <c>ha_array_mismatch</c> and <c>ha_array_store_check</c> when the program needs them.</summary>
    private void EmitArraySafety(StringBuilder output)
    {
        if (!arraySafety)
            return;
        // The type descriptor of the exception object to allocate.
        string mismatchInfo;
        if (arrayMismatchType != null)
            mismatchInfo = TypeInfo(arrayMismatchType);
        else
        {
            // Source-only profiles need no framework dependency just to perform
            // a safe store. This descriptor uses the unchanged exception ABI.
            // The synthesized descriptor describes an object with the layout of the runtime's HaException: its
            // three reference fields (message, inner exception, parameter name) follow the header pointer at
            // one, two and three pointer sizes. Descriptor fields: ABI version 5, object size,
            // 3 reference offsets and their table, kind 0 (HA_TYPE_FIXED), no element size, and the descriptor
            // of SystemException as the base type.
            int pointerBytes = pointerBits / 8;
            output.AppendLine(
                $"@ha_array_mismatch_refs = private constant [3 x i32] [i32 {pointerBytes}, i32 {2 * pointerBytes}, i32 {3 * pointerBytes}]\n@ha_array_mismatch_info = private constant %ha_type_info {{ i32 5, i32 ptrtoint (ptr getelementptr (%ha_exception, ptr null, i32 1) to i32), i32 3, ptr @ha_array_mismatch_refs, i32 0, i32 0, ptr {TypeInfo(ExceptionTypes.Resolve("SystemException")!)} }}"
            );
            mismatchInfo = "@ha_array_mismatch_info";
        }
        // ha_array_mismatch: allocate the exception object. If allocation fails, ha_exception_raise_status
        // raises the exception that corresponds to the context's status instead (out of memory). Otherwise
        // initialize it as ha_exception_init(ctx, object, kind 2 = HA_EX_SYSTEM, no message, no inner
        // exception, no parameter name, no default message), attach the fixed message text as the type's
        // message, and throw it. Throwing makes it the pending exception; the caller then checks for one.
        output.AppendLine(
            $"define private void @ha_array_mismatch(ptr %ctx) {{\nentry:\n  %exception = call ptr @ha_alloc(ptr %ctx, ptr {mismatchInfo})\n  %ok = icmp ne ptr %exception, null\n  br i1 %ok, label %raise, label %oom\noom:\n  call void @ha_exception_raise_status(ptr %ctx, i32 0)\n  ret void\nraise:\n  call void @ha_exception_init(ptr %ctx, ptr %exception, i32 2, ptr null, ptr null, ptr null, i32 0)\n  call void @ha_exception_set_type_message(ptr %exception, ptr @{literals[ArrayMismatchMessage]}, i32 {ArrayMismatchMessage.Length})\n  call void @ha_exception_throw(ptr %ctx, ptr %exception)\n  ret void\n}}"
        );
        // ha_array_store_check: null may be stored into any reference array, so it passes at once. For a
        // non-null value the function finds the run-time type of the array by comparing its descriptor with
        // each reference array type of the program in turn (index numbers these tests).
        output.AppendLine(
            "define private void @ha_array_store_check(ptr %ctx, ptr %array, ptr %value) {\nentry:\n  %nil = icmp eq ptr %value, null\n  br i1 %nil, label %done, label %check\ncheck:"
        );
        int index = 0;
        foreach (var array in arrays.Keys.Where(arrayType => arrayType.Element!.IsReference))
        {
            var element = array.Element!;
            output.AppendLine(
                $"  %match{index} = call i32 @ha_object_type_equals(ptr %array, ptr {TypeInfo(array)})\n  %hit{index} = icmp ne i32 %match{index}, 0\n  br i1 %hit{index}, label %value{index}, label %next{index}\nvalue{index}:"
            );
            // The array has this type. Anything fits an object[]; for other element types the value is tested
            // with the generated test function or with ha_object_is (exact class or a class derived from it).
            if (element == CliType.Object)
                output.AppendLine("  br label %done");
            else
            {
                string call = InterfaceTest(element)
                    ? $"@{InterfaceTestSymbol(element)}(ptr %value)"
                    : $"@ha_object_is(ptr %value, ptr {TypeInfo(element)})";
                output.AppendLine(
                    $"  %allowed{index} = call i32 {call}\n  %valid{index} = icmp ne i32 %allowed{index}, 0\n  br i1 %valid{index}, label %done, label %mismatch"
                );
            }
            output.AppendLine($"next{index}:");
            index++;
        }
        // An array whose type matched none of the known ones is treated as a mismatch.
        output.AppendLine(
            "  br label %mismatch\nmismatch:\n  call void @ha_array_mismatch(ptr %ctx)\n  ret void\ndone:\n  ret void\n}"
        );
    }
}
