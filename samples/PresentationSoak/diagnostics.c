/* Test-only diagnostics; runtime layout and ABI are unchanged. */
#include "nilframework_runtime.h"
#include "esp_heap_caps.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include <stdio.h>
extern HaContext hex_app_context;
extern HaStatus ha_heap_logical_bytes(HaContext *,size_t *);
static size_t baseline_payload,baseline_objects,baseline_handles;
static int baseline_pending;
int presentation_snapshot(int cycle,int frames,int pending){
    HaContext *context=&hex_app_context;
    HaHeapStats stats;
    if(ha_collect(context)!=HA_OK || ha_heap_stats(context,&stats)!=HA_OK)return 1;
    size_t logical;if(ha_heap_logical_bytes(context,&logical)!=HA_OK)return 3;
    size_t handles=0;for(HaHandle *p=context->handles;p;p=p->next)handles++;
    printf("PRESENTATION STATS cycle=%d frames=%d payload=%u logical=%u objects=%u handles=%u pending=%d free=%u largest=%u idf_free=%u stack_free=%u collections=%u\n",
        cycle,frames,(unsigned)stats.allocated_payload_bytes,(unsigned)logical,(unsigned)stats.objects,
        (unsigned)handles,pending,(unsigned)stats.free_payload_bytes,
        (unsigned)stats.largest_free_payload_bytes,
        (unsigned)heap_caps_get_free_size(MALLOC_CAP_8BIT),
        (unsigned)uxTaskGetStackHighWaterMark(NULL),(unsigned)stats.collections);
    if(cycle==2){baseline_payload=logical;baseline_objects=stats.objects;
        baseline_handles=handles;baseline_pending=pending;}
    if(cycle>2 && (logical!=baseline_payload || stats.objects!=baseline_objects ||
        handles!=baseline_handles || pending!=baseline_pending))return 2;
    return 0;
}
