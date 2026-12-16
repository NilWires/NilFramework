// Array.Clear(Array array, int index, int length).
//
// Clearing sets a range of elements to zero bytes, which is the default value of every element type (0, false,
// null, a zeroed struct). That needs no knowledge of the element type beyond its size, which the array's type
// descriptor holds, so one generated function, ha_managed_array_clear, serves all arrays. Intrinsic()
// (Sequences.cs) directs the call to it.
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>True when the program calls Array.Clear, so the generated function is needed.</summary>
    private bool arrayClear;

    /// <summary>Returns the name of the function an Array.Clear call site calls and notes that it is needed.</summary>
    private string ArrayClearRuntime()
    {
        arrayClear = true;
        return "ha_managed_array_clear";
    }

    /// <summary>Emits <c>ha_managed_array_clear(ctx, array, index, count)</c> when the program needs it.</summary>
    private void EmitArrayClear(StringBuilder output)
    {
        if (!arrayClear)
            return;
        // The function is fixed text. Its blocks, in order (exception numbers are HA_EX_* kinds):
        //   entry    a null array raises 7 (ArgumentNullException) in block "null".
        //   bounds   a negative count or index, an index beyond the length, or a count larger than what
        //            remains after the index raises 4 (IndexOutOfRangeException) in block "range". The last
        //            two comparisons are unsigned; the negative cases are tested separately.
        //   empty    a count of 0 returns before the element address is asked for, because index == length
        //            is a valid argument here but not a valid element index.
        //   address  reads the array's type descriptor from the object header, then the element size (field
        //            5, "stride") and the kind (field 4; 2 is HA_TYPE_REFERENCE_ARRAY) from the descriptor, and
        //            asks ha_array_at for the address of element "index". ha_array_at wants the element size
        //            and whether the elements are references, and returns null when it rejects the request;
        //            block "invalid" then raises the exception for the context's status.
        //   size     the number of bytes to clear, count * stride, computed in 64 bits.
        //   loop     stores a zero byte at each offset from 0 to bytes - 1.
        output.AppendLine(
            """
define private void @ha_managed_array_clear(ptr %ctx, ptr %array, i32 %index, i32 %count) {
entry:
  %nil = icmp eq ptr %array, null
  br i1 %nil, label %null, label %bounds
null:
  call void @ha_exception_raise(ptr %ctx, i32 7)
  ret void
bounds:
  %length = call i32 @ha_sequence_length(ptr %ctx, ptr %array)
  %negative = icmp slt i32 %count, 0
  %negativeindex = icmp slt i32 %index, 0
  %upper = icmp ugt i32 %index, %length
  %remaining = sub i32 %length, %index
  %over = icmp ugt i32 %count, %remaining
  %bad1 = or i1 %negative, %negativeindex
  %bad2 = or i1 %upper, %over
  %bad = or i1 %bad1, %bad2
  br i1 %bad, label %range, label %empty
range:
  call void @ha_exception_raise(ptr %ctx, i32 4)
  ret void
empty:
  %zero = icmp eq i32 %count, 0
  br i1 %zero, label %done, label %address
address:
  %type = load ptr, ptr %array
  %strideaddr = getelementptr %ha_type_info, ptr %type, i32 0, i32 5
  %stride = load i32, ptr %strideaddr
  %kindaddr = getelementptr %ha_type_info, ptr %type, i32 0, i32 4
  %kind = load i32, ptr %kindaddr
  %isref = icmp eq i32 %kind, 2
  %refs = zext i1 %isref to i32
  %data = call ptr @ha_array_at(ptr %ctx, ptr %array, i32 %index, i32 %stride, i32 %refs)
  %missing = icmp eq ptr %data, null
  br i1 %missing, label %invalid, label %size
invalid:
  call void @ha_exception_raise_status(ptr %ctx, i32 0)
  ret void
size:
  %n = zext i32 %count to i64
  %s = zext i32 %stride to i64
  %bytes = mul i64 %n, %s
  br label %loop
loop:
  %i = phi i64 [0, %size], [%next, %loop]
  %at = getelementptr i8, ptr %data, i64 %i
  store i8 0, ptr %at, align 1
  %next = add i64 %i, 1
  %more = icmp ult i64 %next, %bytes
  br i1 %more, label %loop, label %done
done:
  ret void
}
"""
        );
    }
}
