#include "nilframework_runtime.h"
#include <stdalign.h>
static int sleeps,bad;static int64_t ticks;
int32_t hex_thread_sleep_ms(int32_t ms){if(ms!=2000)bad++;sleeps++;ticks+=(int64_t)ms*10000;return 0;}int64_t hex_clock_ticks(void){return ticks;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
void abort(void){__builtin_trap();}
int run_resources(void){if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=1;size_t baseline=0;for(int i=0;i<3;i++){int before=sleeps;int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(bad || sleeps-before!=1 || context.roots || context.value_roots || context.handles || context.eh_frames)return 2;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 3;if(i && baseline!=stats.allocated_payload_bytes)return 4;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 5;return 0;}
