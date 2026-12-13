using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool stringArrayConcat;
    private string StringArrayConcatRuntime()
    {
        stringArrayConcat = true;
        RememberArrayTypes(new CliType(TypeKind.Array, Element: CliType.Char));
        return "ha_managed_string_array_concat";
    }
    private void EmitStringArrayConcat(StringBuilder output)
    {
        if (!stringArrayConcat) return;
        string chars = TypeInfo(new CliType(TypeKind.Array, Element: CliType.Char));
        output.AppendLine($$"""
define private ptr @ha_managed_string_array_concat(ptr %ctx, ptr %array) {
entry:
  %frame = alloca %ha_root_frame
  store %ha_root_frame zeroinitializer, ptr %frame
  %roots = alloca [2 x ptr]
  store [2 x ptr] zeroinitializer, ptr %roots
  %charsroot = getelementptr [2 x ptr], ptr %roots, i32 0, i32 1
  store ptr %array, ptr %roots
  %null = icmp eq ptr %array, null
  br i1 %null, label %argument, label %register
argument:
  call void @ha_exception_raise(ptr %ctx, i32 7)
  ret ptr null
register:
  %registered = call i32 @ha_roots_push(ptr %ctx, ptr %frame, ptr %roots, {{SizeType}} 2)
  %ok = icmp eq i32 %registered, 0
  br i1 %ok, label %length, label %registerfailed
registerfailed:
  call void @ha_exception_raise_status(ptr %ctx, i32 0)
  ret ptr null
length:
  %count = call i32 @ha_sequence_length(ptr %ctx, ptr %array)
  br label %scan
scan:
  %i = phi i32 [0, %length], [%next, %scannext]
  %total = phi i32 [0, %length], [%sum, %scannext]
  %more = icmp slt i32 %i, %count
  br i1 %more, label %part, label %allocate
part:
  %slot = call ptr @ha_array_at(ptr %ctx, ptr %array, i32 %i, i32 {{pointerBits / 8}}, i32 1)
  %item = load ptr, ptr %slot
  %nil = icmp eq ptr %item, null
  br i1 %nil, label %scannext, label %partlength
partlength:
  %n = call i32 @ha_sequence_length(ptr %ctx, ptr %item)
  %remaining = sub i32 2147483647, %total
  %overflow = icmp ugt i32 %n, %remaining
  br i1 %overflow, label %oom, label %scannext
scannext:
  %added = phi i32 [0, %part], [%n, %partlength]
  %sum = add i32 %total, %added
  %next = add i32 %i, 1
  br label %scan
oom:
  call void @ha_exception_raise(ptr %ctx, i32 5)
  br label %failed
allocate:
  %chars = call ptr @ha_array_new(ptr %ctx, ptr {{chars}}, i32 %total)
  %allocated = icmp ne ptr %chars, null
  store ptr %chars, ptr %charsroot
  br i1 %allocated, label %copy, label %allocationfailed
allocationfailed:
  call void @ha_exception_raise_status(ptr %ctx, i32 0)
  br label %failed
copy:
  %ci = phi i32 [0, %allocate], [%cnext, %copynext]
  %position = phi i32 [0, %allocate], [%end, %copynext]
  %cmore = icmp slt i32 %ci, %count
  br i1 %cmore, label %copyitem, label %result
copyitem:
  %cslot = call ptr @ha_array_at(ptr %ctx, ptr %array, i32 %ci, i32 {{pointerBits / 8}}, i32 1)
  %citem = load ptr, ptr %cslot
  %cnil = icmp eq ptr %citem, null
  br i1 %cnil, label %copynext, label %copylength
copylength:
  %cn = call i32 @ha_sequence_length(ptr %ctx, ptr %citem)
  br label %character
character:
  %j = phi i32 [0, %copylength], [%jnext, %store]
  %jmore = icmp slt i32 %j, %cn
  br i1 %jmore, label %store, label %copynext
store:
  %ch = call i32 @ha_string_char(ptr %ctx, ptr %citem, i32 %j)
  %at = add i32 %position, %j
  %dest = call ptr @ha_array_at(ptr %ctx, ptr %chars, i32 %at, i32 2, i32 0)
  %short = trunc i32 %ch to i16
  store i16 %short, ptr %dest, align 2
  %jnext = add i32 %j, 1
  br label %character
copynext:
  %size = phi i32 [0, %copyitem], [%cn, %character]
  %end = add i32 %position, %size
  %cnext = add i32 %ci, 1
  br label %copy
result:
  %value = call ptr @ha_string_from_array(ptr %ctx, ptr %chars)
  %hasvalue = icmp ne ptr %value, null
  br i1 %hasvalue, label %done, label %allocationfailed
done:
  call i32 @ha_roots_pop(ptr %ctx, ptr %frame)
  ret ptr %value
failed:
  call i32 @ha_roots_pop(ptr %ctx, ptr %frame)
  ret ptr null
}
""");
    }
}
