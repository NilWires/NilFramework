using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool arrayClear;
    private string ArrayClearRuntime(){arrayClear=true;return "ha_managed_array_clear";}
    private void EmitArrayClear(StringBuilder output)
    {
        if(!arrayClear)return;
        output.AppendLine("""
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
""");
    }
}
