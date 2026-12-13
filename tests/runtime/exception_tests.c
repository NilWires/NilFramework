#include "nilframework_runtime.h"
#include <stdalign.h>
#define CHECK(x) do { if (!(x)) return __LINE__; } while (0)
static const HaType leaf = { HA_RUNTIME_ABI, sizeof(HaObject), 0, NULL, HA_TYPE_FIXED, 0, NULL };

int run_exception_tests(void)
{
    alignas(max_align_t) static unsigned char arena[2048];
    HaContext c;
    HaRootFrame frame = {0};
    HaObject *roots[128];
    for (int i = 0; i < 128; ++i) roots[i] = NULL;
    CHECK(ha_context_init(&c, arena, sizeof(arena)) == HA_OK);
    c.stress_gc = 1;
    CHECK(ha_roots_push(&c, &frame, roots, 128) == HA_OK);
    HaSequence *message = ha_string_repeat(&c, 'i', 3);
    CHECK(message);
    HaObject *inner = ha_exception_new(&c, HA_EX_APPLICATION, &message->header, NULL);
    CHECK(inner); roots[0] = inner;
    message = ha_string_repeat(&c, 'o', 5);
    CHECK(message);
    HaObject *outer = ha_exception_new(&c, HA_EX_INVALID_OPERATION, &message->header, inner);
    CHECK(outer);
    ha_exception_throw(&c, outer); roots[0] = NULL;
    CHECK(ha_exception_matches(&c, HA_EX_EXCEPTION) && ha_exception_matches(&c, HA_EX_SYSTEM));
    CHECK(!ha_exception_matches(&c, HA_EX_ARGUMENT));
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_exception_pending(&c) == outer && ha_exception_inner(&c, outer) == inner);
    CHECK(ha_sequence_length(&c, (HaSequence *)ha_exception_message(&c, outer)) == 5);
    HaHeapStats stats;
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 4);
    roots[0] = ha_exception_take(&c);
    CHECK(!ha_exception_pending(&c) && ha_collect(&c) == HA_OK);
    ha_exception_restore(&c, roots[0]); roots[0] = NULL;
    CHECK(ha_exception_pending(&c) == outer);
    ha_exception_throw(&c, NULL);
    CHECK(ha_exception_kind(&c) == HA_EX_NULL_REFERENCE);
    ha_exception_clear(&c);
    CHECK(ha_collect(&c) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 0);

    int count = 0;
    while (count < 128 && (roots[count] = ha_alloc(&c, &leaf))) ++count;
    CHECK(count > 0 && count < 128 && c.status == HA_OUT_OF_MEMORY);
    size_t allocations = c.allocations;
    ha_exception_raise(&c, HA_EX_OOM);
    CHECK(ha_exception_kind(&c) == HA_EX_OOM && c.allocations == allocations);
    HaSequence *oom_message = (HaSequence *)ha_exception_message(&c, ha_exception_pending(&c));
    CHECK(oom_message && ha_string_char(&c, oom_message, 0) == 'I' && oom_message->length > 0);
    CHECK(c.allocations == allocations && ha_collect(&c) == HA_OK);
    for (int i = 0; i < 128; ++i) roots[i] = NULL;
    CHECK(ha_collect(&c) == HA_OK && ha_exception_kind(&c) == HA_EX_OOM);
    ha_exception_clear(&c);
    CHECK(ha_roots_pop(&c, &frame) == HA_OK);
    CHECK(ha_heap_stats(&c, &stats) == HA_OK && stats.objects == 0);
    return 0;
}
