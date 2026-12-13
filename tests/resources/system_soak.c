#include "nilframework_callbacks.h"
#include <stdalign.h>
alignas(max_align_t) static uint8_t arena[65536];
static HaContext context;
static size_t baseline,largest,objects;
static unsigned iterations;
HaCallbackRegistry hex_callback_registry;
extern int32_t ha_entry(HaContext *);
static int allowed(HaContext *c,void *s){(void)c;(void)s;return 1;}
HaContext *system_boot(unsigned bytes,unsigned stress){
    if(bytes>sizeof(arena) || ha_context_init(&context,arena,bytes)!=HA_OK)return NULL;
    context.stress_gc=stress;iterations=0;
    if(ha_callbacks_bind(&context,&hex_callback_registry,allowed,NULL))return NULL;
    return &context;
}
int system_step(void){
    if(ha_entry(&context)!=255 || context.pending_exception)return 1;
    if(context.roots || context.value_roots || context.eh_frames || context.handles)return 2;
    HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 3;
    if(iterations){if(stats.allocated_payload_bytes!=baseline || stats.largest_free_payload_bytes!=largest || stats.objects!=objects)return 4;}
    else{baseline=stats.allocated_payload_bytes;largest=stats.largest_free_payload_bytes;objects=stats.objects;}
    iterations++;return 0;
}
int system_finish(void){
    if(ha_callbacks_unbind(&context,&hex_callback_registry))return 1;
    context.statics=NULL;HaHeapStats stats;
    if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 2;
    return 0;
}
void abort(void){__builtin_trap();}
int __aeabi_idiv0(int x){(void)x;__builtin_trap();}
int64_t __aeabi_ldiv0(int64_t x){(void)x;__builtin_trap();}
