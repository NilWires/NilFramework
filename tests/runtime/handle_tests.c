#include "nilframework_runtime.h"
#include <stdalign.h>
#define CHECK(x) do { if (!(x)) return __LINE__; } while (0)
static const HaType bytes = { HA_RUNTIME_ABI, sizeof(HaSequence), 0, NULL, HA_TYPE_VALUE_ARRAY, 1, NULL };
typedef struct Value { HaObject *reference; int32_t number; } Value;
static const uint32_t value_refs[] = { offsetof(Value,reference) };
static const HaType value_type = { HA_RUNTIME_ABI, sizeof(Value), 1, value_refs, HA_TYPE_VALUE, 0, NULL };
int run_handle_tests(void)
{
    alignas(max_align_t) unsigned char arena[1024], other_arena[256];
    HaContext c, other;
    HaHandle h = {0}, second = {0}; HaBuffer buffer = {0}; HaHeapStats stats;
    CHECK(ha_context_init(&c,arena,sizeof(arena)) == HA_OK);
    CHECK(ha_context_init(&other,other_arena,sizeof(other_arena)) == HA_OK);
    HaSequence *array = ha_array_new(&c,&bytes,8); CHECK(array);
    CHECK(ha_handle_acquire(&c,&h,&array->header) == HA_OK);
    CHECK(ha_handle_acquire(&c,&h,NULL) == HA_BAD_ARGUMENT);
    CHECK(ha_handle_release(&other,&h) == HA_BAD_ARGUMENT);
    CHECK(ha_handle_acquire(&other,&second,&array->header) == HA_INVALID_REFERENCE);
    CHECK(ha_buffer_acquire(&c,&buffer,array,2,4,1) == HA_OK);
    CHECK(buffer.bytes == 4); ((unsigned char *)buffer.data)[0] = 73;
    CHECK(ha_handle_release(&c,&h) == HA_OK && !ha_handle_get(&h));
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c,&stats) == HA_OK && stats.objects == 1);
    CHECK(*(unsigned char *)ha_array_at(&c,array,2,1,0) == 73);
    CHECK(ha_buffer_release(&c,&buffer) == HA_OK && !buffer.data && !buffer.bytes);
    CHECK(ha_buffer_release(&c,&buffer) == HA_BAD_ARGUMENT);
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c,&stats) == HA_OK && stats.objects == 0 && !c.handles);
    HaRootFrame frame = {0}; HaValueRoot root = {0}; Value value = {0};
    CHECK(ha_roots_push(&c,&frame,NULL,0) == HA_OK);
    CHECK(ha_value_root_push(&c,&root,&frame,&value,&value_type) == HA_OK);
    CHECK(ha_value_root_push(&c,&root,&frame,&value,&value_type) == HA_BAD_ARGUMENT);
    value.reference = (HaObject *)ha_array_new(&c,&bytes,8); CHECK(value.reference);
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c,&stats) == HA_OK && stats.objects == 1);
    /* The root scans the current field, rather than a stale copy in a root slot. */
    value.reference = NULL;
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c,&stats) == HA_OK && stats.objects == 0);
    CHECK(ha_roots_pop(&c,&frame) == HA_OK && !c.value_roots && !root.owner);
    static const HaType wide_array = { HA_RUNTIME_ABI, (sizeof(HaSequence)+7u)&~7u, 0, NULL, HA_TYPE_VALUE_ARRAY, 8, NULL };
    HaSequence *wide=ha_array_new(&c,&wide_array,3); CHECK(wide);
    CHECK(ha_buffer_acquire(&c,&buffer,wide,1,2,8)==HA_OK && buffer.bytes==16);
    CHECK(((uintptr_t)buffer.data&7u)==0);
    ((uint64_t *)buffer.data)[0]=UINT64_C(0xfedcba9876543210);
    CHECK(ha_collect(&c)==HA_OK);
    CHECK(*(uint64_t *)ha_array_at(&c,wide,1,8,0)==UINT64_C(0xfedcba9876543210));
    CHECK(ha_buffer_release(&c,&buffer)==HA_OK && ha_collect(&c)==HA_OK);
    CHECK(ha_heap_stats(&c,&stats)==HA_OK && stats.objects==0);
    return 0;
}
