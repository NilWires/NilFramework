/* Test-only GC wrapper: heap.c's collector definition is renamed in the
 * external build directory. Its body is unchanged; every real GC is observed. */
#include "nilframework_marshalling.h"
#include <stdalign.h>
alignas(max_align_t) static uint8_t arena[65536];
static HaContext context;
static size_t baseline,largest,objects;
HaCallbackRegistry hex_callback_registry;
uint64_t hex_soak_report[14];
extern int32_t ha_entry(HaContext *);
extern HaStatus ha_collect_impl(HaContext *);
#if defined(_WIN32) && defined(__x86_64__)
__declspec(dllimport) int QueryPerformanceCounter(int64_t *);
__declspec(dllimport) int QueryPerformanceFrequency(int64_t *);
static uint64_t ticks(void) {int64_t n=0;QueryPerformanceCounter(&n);return (uint64_t)n;}
#else
static uint64_t ticks(void) {return 0;}
#endif
static void observe(HaContext *c) {
    HaHeapStats s;if(ha_heap_stats(c,&s)!=HA_OK)return;
    if(s.allocated_payload_bytes>hex_soak_report[3])hex_soak_report[3]=s.allocated_payload_bytes;
    if(s.objects>hex_soak_report[4])hex_soak_report[4]=s.objects;
    if(s.allocated_payload_bytes+s.block_overhead_bytes>hex_soak_report[12])hex_soak_report[12]=s.allocated_payload_bytes+s.block_overhead_bytes;
    if(s.block_overhead_bytes>hex_soak_report[13])hex_soak_report[13]=s.block_overhead_bytes;
}
HaStatus ha_collect(HaContext *c) {
    observe(c);uint64_t begin=ticks();HaStatus status=ha_collect_impl(c);uint64_t elapsed=ticks()-begin;
    if(elapsed>hex_soak_report[8])hex_soak_report[8]=elapsed;
    hex_soak_report[9]+=elapsed;return status;
}
static int allowed(HaContext *c,void *state) {(void)c;(void)state;return 1;}
int32_t init_soak(void) {
    for(int i=0;i<14;i++)hex_soak_report[i]=0;
#if defined(_WIN32) && defined(__x86_64__)
    int64_t frequency=0;QueryPerformanceFrequency(&frequency);hex_soak_report[10]=(uint64_t)frequency;
#endif
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;
    context.stress_gc=1;
    if(ha_callbacks_bind(&context,&hex_callback_registry,allowed,NULL))return 2;
    baseline=largest=objects=0;return 0;
}
int32_t step_soak(void) {
        int32_t result=ha_entry(&context);
        if(result!=255 || context.pending_exception)return 1000+result;
        if(context.roots || context.value_roots || context.handles || context.eh_frames)return 3;
        HaHeapStats s;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&s)!=HA_OK)return 4;
        if(s.objects!=s.literal_objects)return 5;
        if(!hex_soak_report[0]){baseline=s.allocated_payload_bytes;largest=s.largest_free_payload_bytes;objects=s.objects;}
        if(s.allocated_payload_bytes!=baseline || s.largest_free_payload_bytes!=largest || s.objects!=objects)return 6;
        hex_soak_report[0]++;hex_soak_report[5]=s.largest_free_payload_bytes;hex_soak_report[6]=baseline;hex_soak_report[7]=s.allocated_payload_bytes;
    return 0;
}
int32_t end_soak(void) {
    hex_soak_report[1]=context.collections;hex_soak_report[2]=context.allocations;
    if(ha_callbacks_unbind(&context,&hex_callback_registry))return 7;
    return 0;
}
int32_t run_soak(int32_t iterations) {
    int status=init_soak();if(status)return status;
    for(int32_t i=0;i<iterations;i++){status=step_soak();if(status)return status;}
    return end_soak();
}
void abort(void) {__builtin_trap();}
int __aeabi_idiv0(int x) {(void)x;__builtin_trap();}
int64_t __aeabi_ldiv0(int64_t x) {(void)x;__builtin_trap();}
