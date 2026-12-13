#include "profile.h"
#include <stdalign.h>
alignas(max_align_t) static unsigned char hex_demo_arena[HEX_DEMO_HEAP_BYTES];
HaContext hex_demo_context;
volatile HexDemoProfile hex_demo_profile;
int32_t hex_demo_runtime_init(int32_t stress_gc)
{
    hex_demo_profile = (HexDemoProfile){0};
    hex_demo_profile.min_free_payload = HEX_DEMO_HEAP_BYTES;
    int32_t status = (int32_t)ha_context_init(&hex_demo_context, hex_demo_arena, sizeof(hex_demo_arena));
    hex_demo_context.stress_gc = (uint32_t)(stress_gc != 0);
    return status;
}
void hex_demo_checkpoint(int32_t phase)
{
    HaHeapStats stats;
    if (ha_heap_stats(&hex_demo_context, &stats) != HA_OK) return;
    hex_demo_profile.samples++;
    hex_demo_profile.phase = (uint32_t)phase;
    if (stats.objects > hex_demo_profile.max_objects) hex_demo_profile.max_objects = (uint32_t)stats.objects;
    if (stats.allocated_payload_bytes > hex_demo_profile.max_allocated_payload)
        hex_demo_profile.max_allocated_payload = (uint32_t)stats.allocated_payload_bytes;
    if (stats.free_payload_bytes < hex_demo_profile.min_free_payload)
        hex_demo_profile.min_free_payload = (uint32_t)stats.free_payload_bytes;
    uint32_t unavailable = (uint32_t)(stats.arena_bytes - stats.free_payload_bytes);
    if (unavailable > hex_demo_profile.max_unavailable_heap)
        hex_demo_profile.max_unavailable_heap = unavailable;
    hex_demo_profile.allocations = (uint32_t)stats.allocations;
    hex_demo_profile.collections = (uint32_t)stats.collections;
}
int32_t hex_demo_finish(void)
{
    hex_demo_checkpoint(6);
    hex_demo_profile.exception_kind = (uint32_t)ha_exception_kind(&hex_demo_context);
    for (HaHandle *h = hex_demo_context.handles; h; h = h->next) hex_demo_profile.final_handles++;
    if (hex_demo_context.roots || hex_demo_context.value_roots || hex_demo_context.eh_frames ||
        hex_demo_context.eh_stop)
        hex_demo_profile.final_roots = 1;
    if (hex_demo_profile.exception_kind || hex_demo_profile.final_handles || hex_demo_profile.final_roots)
        return -1;
    /* This sample tears down its VM after each iteration. Compiler-created
     * static storage is a legitimate context root until this explicit teardown. */
    hex_demo_context.statics = NULL;
    if (ha_collect(&hex_demo_context) != HA_OK) return -2;
    HaHeapStats stats;
    if (ha_heap_stats(&hex_demo_context, &stats) != HA_OK) return -3;
    hex_demo_profile.final_objects = (uint32_t)stats.objects;
    return stats.objects == stats.literal_objects ? 0 : -4;
}
