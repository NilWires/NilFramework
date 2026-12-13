#include "nilframework_callbacks.h"
#include <stdalign.h>
alignas(max_align_t) static unsigned char arena[65536];
static HaContext context;
HaCallbackRegistry hex_callback_registry;
int hex_callback_guard_allowed=1;
extern int32_t ha_entry(HaContext *);
static int allowed(HaContext *c,void *state) { (void)c;(void)state;return hex_callback_guard_allowed; }
int32_t run_callbacks(void) {
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;
    context.stress_gc=1;
    if(ha_callbacks_bind(&context,&hex_callback_registry,allowed,NULL)!=HA_CALLBACK_OK)return 2;
    int32_t result=ha_entry(&context);
    if(context.pending_exception)return 3;
    if(result)return result;
    if(context.roots || context.eh_frames || context.handles)return 4;
    if(ha_callbacks_unbind(&context,&hex_callback_registry)!=HA_CALLBACK_OK)return 5;
    if(ha_collect(&context)!=HA_OK)return 6;
    HaHeapStats stats;
    if(ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 9;
    /* A second bind/unbind must not inherit old registrations or handles. */
    if(ha_callbacks_bind(&context,&hex_callback_registry,allowed,NULL)!=HA_CALLBACK_OK)return 7;
    if(ha_callbacks_unbind(&context,&hex_callback_registry)!=HA_CALLBACK_OK)return 8;
    return 0;
}
void abort(void) { __builtin_trap(); }
int __aeabi_idiv0(int x) { (void)x; __builtin_trap(); }
int64_t __aeabi_ldiv0(int64_t x) { (void)x; __builtin_trap(); }
