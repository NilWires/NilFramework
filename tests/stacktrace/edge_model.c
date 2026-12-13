#include "nilframework_stacktrace.h"
extern HaContext *model_trace_context(void);
static HaHandle pressure;
static HaType block;
int32_t model_trace_pressure(void){
    HaContext *c=model_trace_context();HaHeapStats stats;
    if(pressure.owner || ha_collect(c)!=HA_OK || ha_heap_stats(c,&stats)!=HA_OK)return -1;
    block=(HaType){HA_RUNTIME_ABI,(uint32_t)stats.largest_free_payload_bytes,0,NULL,HA_TYPE_FIXED,0,NULL};
    HaObject *object=ha_alloc(c,&block);return object && ha_handle_acquire(c,&pressure,object)==HA_OK?0:-2;
}
void model_trace_unpressure(void){if(ha_handle_release(model_trace_context(),&pressure)!=HA_OK)__builtin_trap();}
