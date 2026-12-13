#include "nilframework_marshalling.h"
#include <stdalign.h>
alignas(max_align_t) static unsigned char arena[65536];
static HaContext context;
HaCallbackRegistry hex_callback_registry;
extern int32_t ha_entry(HaContext *);
static int allowed(HaContext *c,void *state) {(void)c;(void)state;return 1;}
int32_t run_marshalling(void) {
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1000;
    context.stress_gc=1;
    if(ha_callbacks_bind(&context,&hex_callback_registry,allowed,NULL))return 1001;
    uint32_t live=0;
    for(int i=0;i<4;i++) {
        int32_t result=ha_entry(&context);
        if(context.pending_exception)return 1100+ha_exception_kind(&context);
        if(result!=255)return result;
        if(context.roots || context.value_roots || context.handles || context.eh_frames)return 1002;
        HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 1004;
        if(i && stats.objects!=live)return 1005;
        live=stats.objects;
    }
    if(ha_callbacks_unbind(&context,&hex_callback_registry))return 1003;
    /* Exclusive test-context teardown: Device's initialized static storage is
     * intentionally a live GC root until the context itself is destroyed. */
    if(!context.statics || context.statics->next)return 1006;
    context.statics=NULL;
    HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 1007;
    return 0;
}
void abort(void) {__builtin_trap();}
int __aeabi_idiv0(int x) {(void)x;__builtin_trap();}
int64_t __aeabi_ldiv0(int64_t x) {(void)x;__builtin_trap();}
