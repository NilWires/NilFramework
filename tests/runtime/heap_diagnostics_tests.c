#include "nilframework_runtime.h"
#include <stdalign.h>
extern HaStatus ha_heap_logical_bytes(HaContext *,size_t *);
static alignas(max_align_t) unsigned char arena[16384];
static HaContext context;
int run_heap_diagnostics(void){
    const HaType fixed={HA_RUNTIME_ABI,sizeof(HaObject)+1,0,NULL,HA_TYPE_FIXED,0,NULL};
    const HaType array={HA_RUNTIME_ABI,sizeof(HaSequence),0,NULL,HA_TYPE_VALUE_ARRAY,1,NULL};
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;
    HaObject *slots[2]={NULL,NULL};HaRootFrame frame={0};
    if(ha_roots_push(&context,&frame,slots,2)!=HA_OK)return 2;
    slots[0]=ha_alloc(&context,&fixed);slots[1]=(HaObject *)ha_array_new(&context,&array,7);
    size_t bytes=0;HaHeapStats stats;
    if(!slots[0] || !slots[1] || ha_collect(&context)!=HA_OK)return 3;
    if(ha_heap_logical_bytes(&context,&bytes)!=HA_OK || bytes!=sizeof(HaObject)+1+sizeof(HaSequence)+7)return 4;
    if(ha_heap_stats(&context,&stats)!=HA_OK || stats.allocated_payload_bytes<=bytes)return 5;
    slots[0]=NULL;if(ha_collect(&context)!=HA_OK || ha_heap_logical_bytes(&context,&bytes)!=HA_OK || bytes!=sizeof(HaSequence)+7)return 6;
    slots[1]=NULL;if(ha_collect(&context)!=HA_OK || ha_heap_logical_bytes(&context,&bytes)!=HA_OK || bytes)return 7;
    if(ha_heap_logical_bytes(&context,NULL)!=HA_BAD_ARGUMENT)return 8;
    context.collecting=1;HaStatus status=ha_heap_logical_bytes(&context,&bytes);context.collecting=0;
    if(status!=HA_BUSY)return 9;
    return ha_roots_pop(&context,&frame)==HA_OK?0:10;
}
