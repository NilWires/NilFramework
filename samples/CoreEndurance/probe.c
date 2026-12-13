/* Test-only diagnostics for NUCLEO-G491RE; no external pin or bus access. */
#include "nilframework_stm32_hal.h"
#include "nilframework_runtime.h"
#include "nilframework_callbacks.h"
#include <stdio.h>
#include <stdint.h>
extern HaContext hex_app_context;
extern HaCallbackRegistry hex_callback_registry;
extern uint32_t _estack, _ebss;
extern unsigned char _Min_Stack_Size[];
extern int32_t hex_console_write(const uint8_t *,int32_t);
static uint32_t *bottom,*paint_end;
static uint32_t gc_max_cycles,sampled_occupied_peak;
static size_t base_payload,base_objects,base_largest;
static int run_token;
#define PAINT 0xa59c37e1u
static int write_line(const char *text,int n,size_t capacity)
{
    return n>0 && (size_t)n<capacity && hex_console_write((const uint8_t *)text,n)==n ? 0 : -1;
}
void core_soak_sample(void)
{
    HaHeapStats stats;
    if(ha_heap_stats(&hex_app_context,&stats)==HA_OK){
        uint32_t occupied=(uint32_t)(stats.arena_bytes-stats.free_payload_bytes);
        if(occupied>sampled_occupied_peak)sampled_occupied_peak=occupied;
    }
}
int core_soak_call(int token,int left,int right,int *result)
{
    const HaCallbackSignature signature={HA_CALLBACK_I32,2,{HA_CALLBACK_I32,HA_CALLBACK_I32}};
    HaCallbackValue arguments[2]={{.i32=left},{.i32=right}},value={0};
    core_soak_sample();
    int status=ha_callback_invoke(&hex_callback_registry,token,&signature,arguments,&value);
    *result=status==HA_CALLBACK_OK?value.i32:0;
    return status;
}
int core_soak_init(int token,int duration)
{
    uintptr_t top=(uintptr_t)&_estack,bytes=(uintptr_t)_Min_Stack_Size,sp;
    __asm__ volatile("mrs %0, msp":"=r"(sp));
    if(bytes<1024 || bytes>32768 || top<bytes || top-bytes<(uintptr_t)&_ebss || sp<=top-bytes+512 || sp>top)return -1;
    bottom=(uint32_t *)(top-bytes);
    paint_end=(uint32_t *)((sp-256)&~(uintptr_t)3);
    uint32_t primask=__get_PRIMASK();__disable_irq();
    for(volatile uint32_t *p=bottom;p<paint_end;p++)*p=PAINT;
    __set_PRIMASK(primask);
    CoreDebug->DEMCR|=CoreDebug_DEMCR_TRCENA_Msk;
    DWT->CYCCNT=0;DWT->CTRL|=DWT_CTRL_CYCCNTENA_Msk;
    if(!(DWT->CTRL&DWT_CTRL_CYCCNTENA_Msk))return -2;
    run_token=token;
    char line[100];int n=snprintf(line,sizeof(line),"CORE_START token=%d seconds=%d cpu_hz=%lu\r\n",token,duration,(unsigned long)SystemCoreClock);
    return write_line(line,n,sizeof(line));
}
int core_soak_snapshot(int round,int elapsed,int pending,int emit)
{
    uint32_t before=DWT->CYCCNT;
    HaStatus status=ha_collect(&hex_app_context);
    uint32_t cycles=DWT->CYCCNT-before;
    if(cycles>gc_max_cycles)gc_max_cycles=cycles;
    HaHeapStats stats;
    if(status!=HA_OK || ha_heap_stats(&hex_app_context,&stats)!=HA_OK)return -1;
    int handles=0;for(HaHandle *h=hex_app_context.handles;h;h=h->next)handles++;
    if(!round){base_payload=stats.allocated_payload_bytes;base_objects=stats.objects;base_largest=stats.largest_free_payload_bytes;}
    int failed=handles || pending || stats.allocated_payload_bytes>base_payload+256 || stats.objects>base_objects+2 || stats.largest_free_payload_bytes+512<base_largest;
    uint32_t *first=bottom;while(first<paint_end && *(volatile uint32_t *)first==PAINT)first++;
    uint32_t stack_upper=(uint32_t)((uintptr_t)&_estack-(uintptr_t)first);
    if(first==bottom)failed=1;
    if(emit || failed){
        char line[480];
        int n=snprintf(line,sizeof(line),"CORE token=%d round=%d elapsed_ms=%d heap=%lu objects=%lu free=%lu largest=%lu handles=%d pending=%d allocations=%lu gc=%lu sampled_occupied_peak=%lu stack_upper=%lu gc_max_cycles=%lu cpu_hz=%lu failed=%d done=%d\r\n",
            run_token,round,elapsed,(unsigned long)stats.allocated_payload_bytes,(unsigned long)stats.objects,(unsigned long)stats.free_payload_bytes,
            (unsigned long)stats.largest_free_payload_bytes,handles,pending,(unsigned long)stats.allocations,(unsigned long)stats.collections,
            (unsigned long)sampled_occupied_peak,(unsigned long)stack_upper,(unsigned long)gc_max_cycles,(unsigned long)SystemCoreClock,failed,emit==2);
        if(write_line(line,n,sizeof(line)))return -2;
    }
    return failed?-3:0;
}
