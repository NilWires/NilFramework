#include "nilframework_runtime.h"
#include <stdalign.h>

typedef struct Leaf { HaObject header; int32_t value; } Leaf;
static const HaType leaf_type = { HA_RUNTIME_ABI, sizeof(Leaf), 0, NULL, HA_TYPE_FIXED, 0, NULL };
alignas(max_align_t) static unsigned char arena[4096];
static HaContext context;

extern void device_simulator_reset(void);
extern int device_simulator_finish(void);
HaContext *test_context(void)
{
    if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK) return NULL;
    context.stress_gc = 1;
    device_simulator_reset();
    return &context;
}

const HaType *test_leaf_type(void) { return &leaf_type; }

int test_live_count(HaContext *c)
{
    HaHeapStats stats;
    if (ha_heap_stats(c, &stats) != HA_OK) return -1;
    return (int)stats.objects;
}

int test_finish(HaContext *c)
{
    if (device_simulator_finish()) return -7;
    if (c->roots != NULL || c->value_roots != NULL || c->eh_frames != NULL || c->eh_stop != NULL) return -2;
    if (ha_exception_pending(c)) return -5;
    if (c->handles) return -6;
    c->statics = NULL; /* Test teardown, after managed execution has ended. */
    if (ha_collect(c) != HA_OK) return -3;
    HaHeapStats stats;
    if (ha_heap_stats(c, &stats) != HA_OK) return -4;
    return (int)(stats.objects - stats.literal_objects);
}
int test_pending_kind(HaContext *c) { return ha_exception_kind(c); }
int native_raise(int value)
{
    if ((value & 1) == 0) ha_exception_raise(&context, HA_EX_INVALID_OPERATION);
    return value;
}
int test_fault_finish(HaContext *c)
{
    if (c->roots || !ha_exception_pending(c)) return -1;
    if (ha_collect(c) != HA_OK || !ha_exception_pending(c)) return -2;
    ha_exception_clear(c);
    return test_finish(c);
}
