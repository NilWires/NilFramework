#include "nilframework_callbacks.h"
#include <stdalign.h>
#include "oracle.h"
static alignas(max_align_t) uint8_t arena[131072];
static HaContext context;
HaCallbackRegistry hex_callback_registry;
extern int32_t ha_entry(HaContext *, int32_t);
static HaHandle pressure_handles[128];
static HaType pressure_types[128];
static unsigned pressure_count;
void collection_collect(void) { if(ha_collect(&context)!=HA_OK)__builtin_trap(); }
int32_t collection_objects(void) { HaHeapStats stats; if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap(); return (int32_t)(stats.objects-stats.literal_objects); }
void collection_pressure(void)
{
    if(pressure_count)__builtin_trap();
    collection_collect();
    for(unsigned i=0;i<128;i++) {
        HaHeapStats stats; if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap();
        if(stats.largest_free_payload_bytes<sizeof(HaObject))return;
        pressure_types[i]=(HaType){HA_RUNTIME_ABI,(uint32_t)stats.largest_free_payload_bytes,0,NULL,HA_TYPE_FIXED,0,NULL};
        HaObject *object=ha_alloc(&context,&pressure_types[i]);
        if(!object || ha_handle_acquire(&context,&pressure_handles[i],object)!=HA_OK)__builtin_trap();
        pressure_count++;
    }
    __builtin_trap();
}
void collection_unpressure(void)
{
    while(pressure_count)if(ha_handle_release(&context,&pressure_handles[--pressure_count])!=HA_OK)__builtin_trap();
    collection_collect();
}
int32_t run_collections(void)
{
    for(int stress=0;stress<2;stress++) {
        if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1000;
        context.stress_gc=stress;
        size_t baseline=0;
        for(int repeat=0;repeat<2;repeat++)for(int i=0;i<6;i++) {
            int32_t result=ha_entry(&context,seeds[i]);
            if(context.pending_exception)return 1100+ha_exception_kind(&context);
            if(result!=expected[i])return 10+i;
            if(context.roots || context.value_roots || context.handles || context.eh_frames || pressure_count)return 1001;
            HaHeapStats stats;
            if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 1002;
            // Literal caches may grow across seeds; all other live data is static state.
            size_t live=stats.objects-stats.literal_objects;
            if(i==0 && repeat==0)baseline=live;
            if(live!=baseline)return 1003;
        }
        context.statics=NULL;
        collection_collect();
        if(collection_objects()!=0)return 1004;
    }
    return 0;
}
void abort(void) { __builtin_trap(); }
int __aeabi_idiv0(int value) { (void)value; __builtin_trap(); }
int64_t __aeabi_ldiv0(int64_t value) { (void)value; __builtin_trap(); }
