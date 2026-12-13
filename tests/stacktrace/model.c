#include "nilframework_stacktrace.h"
#include <stdalign.h>
static HaContext context;
alignas(max_align_t) static unsigned char arena[65536];
extern int32_t ha_entry(HaContext *);
void abort(void){__builtin_trap();}
HaContext *model_trace_context(void){return &context;}
void model_trace_collect(void){if(ha_collect(&context)!=HA_OK)__builtin_trap();}
int32_t model_trace_records(void){return hex_trace_records(&context);}
static int strong_record_contract(void){
    static const uint16_t name[]={'p','r','o','b','e'};
    HexTraceFrame trace={name,5,0,NULL,0,0};HaRootFrame frame={0};HaValueRoot value={0};HaHandle strong={0};
    if(ha_roots_push(&context,&frame,NULL,0)!=HA_OK || ha_value_root_push(&context,&value,&frame,&trace,&hex_trace_frame_type)!=HA_OK)return 10;
    ha_exception_raise(&context,HA_EX_INVALID_OPERATION);
    HaHandle *owned=context.handles;
    if(!owned || !hex_trace_handle(owned) || ha_handle_acquire(&context,&strong,owned->object)!=HA_OK || hex_trace_handle(&strong))return 11;
    ha_exception_clear(&context);ha_roots_pop(&context,&frame);
    if(ha_collect(&context)!=HA_OK || context.handles!=&strong || hex_trace_records(&context)!=0 || !strong.object->type)return 12;
    if(ha_handle_release(&context,&strong)!=HA_OK || ha_collect(&context)!=HA_OK || context.handles)return 13;
    return 0;
}
int run_trace(void){
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;
    context.stress_gc=1;
    int contract=strong_record_contract();if(contract)return contract;
    size_t baseline=0;
    for(int i=0;i<3;i++){
        int result=ha_entry(&context);if(result!=255 || context.pending_exception)return result+1000;
        if(context.roots || context.value_roots || context.eh_frames)return 2;
        if(ha_collect(&context)!=HA_OK || hex_trace_records(&context)!=0 || context.handles)return 3;
        HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)return 4;
        if(i && baseline!=stats.allocated_payload_bytes)return 5;baseline=stats.allocated_payload_bytes;
    }
    context.statics=NULL;HaHeapStats stats;
    return ha_collect(&context)==HA_OK && ha_heap_stats(&context,&stats)==HA_OK && stats.objects==stats.literal_objects?0:6;
}
