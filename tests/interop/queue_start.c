#include "nilframework_callback_queue.h"
#include <stdalign.h>
alignas(max_align_t) static uint8_t arena[65536];
static HaContext context;
HaCallbackRegistry hex_callback_registry;
int hex_queue_guard_allowed=1;
extern int32_t ha_entry(HaContext *);
static int allowed(HaContext *c,void *state) {(void)c;(void)state;return hex_queue_guard_allowed;}
int32_t run_queue(void) {
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1000;
    context.stress_gc=1;hex_queue_guard_allowed=1;
    if(ha_callbacks_bind(&context,&hex_callback_registry,allowed,NULL))return 1001;
    int32_t result=ha_entry(&context);
    if(context.pending_exception)return 1100+ha_exception_kind(&context);
    if(result!=255)return result;
    if(context.roots || context.value_roots || context.handles || context.eh_frames)return 1002;
    if(ha_callbacks_unbind(&context,&hex_callback_registry))return 1003;
    HaHeapStats stats;
    if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 1004;
    return 0;
}
void abort(void) {__builtin_trap();}
int __aeabi_idiv0(int x) {(void)x;__builtin_trap();}
int64_t __aeabi_ldiv0(int64_t x) {(void)x;__builtin_trap();}
