#include "nilframework_runtime.h"
#include "probe.h"
#include <stdalign.h>
#ifndef HEX_DEMO_HEAP_BYTES
#define HEX_DEMO_HEAP_BYTES 16384
#endif
alignas(max_align_t) static unsigned char hex_smoke_arena[HEX_DEMO_HEAP_BYTES];
static HaContext context;
HexSmokeReport nilframework_smoke_report;
volatile int32_t nilframework_smoke_result, nilframework_smoke_exception;
volatile uint32_t nilframework_smoke_iteration;
extern int32_t ha_entry(HaContext *);

int32_t nilframework_smoke_step(void)
{
    HexSmokeReport *r=&nilframework_smoke_report;
    *r=(HexSmokeReport){.iteration=nilframework_smoke_iteration++, .checks=-1};
    r->stress=r->iteration&1u;
    if(ha_context_init(&context,hex_smoke_arena,sizeof(hex_smoke_arena))!=HA_OK) return 0;
    context.stress_gc=r->stress;
    r->checks=nilframework_smoke_result=ha_entry(&context);
    r->exception=nilframework_smoke_exception=ha_exception_kind(&context);
    if(r->checks!=255 || r->exception || context.roots || context.value_roots || context.eh_frames || context.handles) return 0;
    HaHeapStats before,after;
    if(ha_heap_stats(&context,&before)!=HA_OK || ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&after)!=HA_OK) return 0;
    /* Entry left an unreachable self-cycle, arrays and boxed values. Collection
       must reclaim objects. Static storage and interned literals remain rooted. */
    if(before.objects<=after.objects) return 0;
    r->reclaimed=(uint32_t)(before.objects-after.objects);
    r->live_objects=(uint32_t)after.objects;
    size_t steady=after.allocated_payload_bytes;
    /* Reuse the same context: static initialization and GC roots must remain valid. */
    if(ha_entry(&context)!=255 || ha_exception_pending(&context) || context.roots || context.value_roots || context.eh_frames || context.handles) return 0;
    if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&after)!=HA_OK || after.allocated_payload_bytes!=steady || after.objects!=r->live_objects) return 0;
    r->allocations=(uint32_t)after.allocations;
    r->collections=(uint32_t)after.collections;
    r->gc_ok=1;
    return 1;
}
