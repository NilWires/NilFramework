// Executable specification of the ABI boundary before C# object lowering is enabled.
// Intentionally target-specific: pointer-size fields must match the C structures.
internal static class RootProtocolIr
{
    public static string Create(bool arm) => """
        %HaRootFrame = type { ptr, ptr, USIZE, ptr }
        @ha_runtime_abi_5 = external constant i32
        declare ptr @test_context()
        declare ptr @test_leaf_type()
        declare i32 @test_live_count(ptr)
        declare i32 @ha_roots_push(ptr, ptr, ptr, USIZE)
        declare i32 @ha_roots_pop(ptr, ptr)
        declare ptr @ha_alloc(ptr, ptr)
        declare i32 @ha_collect(ptr)

        define i32 @root_protocol() {
        entry:
          %frame = alloca %HaRootFrame, align ALIGN
          %slots = alloca [2 x ptr], align ALIGN
          store %HaRootFrame zeroinitializer, ptr %frame, align ALIGN
          store [2 x ptr] zeroinitializer, ptr %slots, align ALIGN
          %abi = load i32, ptr @ha_runtime_abi_5
          %abi_ok = icmp eq i32 %abi, 5
          br i1 %abi_ok, label %boot, label %abi_fail
        abi_fail:
          ret i32 -1
        boot:
          %context = call ptr @test_context()
          %type = call ptr @test_leaf_type()
          %context_ok = icmp ne ptr %context, null
          br i1 %context_ok, label %register, label %abi_fail
        register:
          %registered = call i32 @ha_roots_push(ptr %context, ptr %frame, ptr %slots, USIZE 2)
          %registered_ok = icmp eq i32 %registered, 0
          br i1 %registered_ok, label %first, label %abi_fail
        first:
          %a = call ptr @ha_alloc(ptr %context, ptr %type)
          store ptr %a, ptr %slots, align ALIGN
          %a_ok = icmp ne ptr %a, null
          br i1 %a_ok, label %write_a, label %failure
        write_a:
          %value = getelementptr i8, ptr %a, USIZE OFFSET
          store i32 42, ptr %value, align 4
          %b = call ptr @ha_alloc(ptr %context, ptr %type)
          %slot1 = getelementptr [2 x ptr], ptr %slots, USIZE 0, USIZE 1
          store ptr %b, ptr %slot1, align ALIGN
          %b_ok = icmp ne ptr %b, null
          br i1 %b_ok, label %check_both, label %failure
        check_both:
          %collected = call i32 @ha_collect(ptr %context)
          %count = call i32 @test_live_count(ptr %context)
          %count_ok = icmp eq i32 %count, 2
          %collect_ok = icmp eq i32 %collected, 0
          %retained = load ptr, ptr %slots, align ALIGN
          %address_ok = icmp eq ptr %retained, %a
          %after = load i32, ptr %value, align 4
          %value_ok = icmp eq i32 %after, 42
          %ok1 = and i1 %count_ok, %collect_ok
          %ok2 = and i1 %address_ok, %value_ok
          %both_ok = and i1 %ok1, %ok2
          br i1 %both_ok, label %release_first, label %failure
        release_first:
          store ptr null, ptr %slots, align ALIGN
          %collected2 = call i32 @ha_collect(ptr %context)
          %count2 = call i32 @test_live_count(ptr %context)
          %count2_ok = icmp eq i32 %count2, 1
          %collect2_ok = icmp eq i32 %collected2, 0
          %one_ok = and i1 %count2_ok, %collect2_ok
          br i1 %one_ok, label %release_all, label %failure
        release_all:
          %popped = call i32 @ha_roots_pop(ptr %context, ptr %frame)
          %collected3 = call i32 @ha_collect(ptr %context)
          %count3 = call i32 @test_live_count(ptr %context)
          %pop_ok = icmp eq i32 %popped, 0
          %collect3_ok = icmp eq i32 %collected3, 0
          %count3_ok = icmp eq i32 %count3, 0
          %ok3 = and i1 %pop_ok, %collect3_ok
          %all_ok = and i1 %ok3, %count3_ok
          %result = select i1 %all_ok, i32 0, i32 -3
          ret i32 %result
        failure:
          %cleanup = call i32 @ha_roots_pop(ptr %context, ptr %frame)
          ret i32 -2
        }
        """.Replace("USIZE", arm ? "i32" : "i64").Replace("ALIGN", arm ? "4" : "8").Replace("OFFSET", arm ? "4" : "8");
}
