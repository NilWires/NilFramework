#include "nilframework_stm32_rtc.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[16384];
void abort(void){__builtin_trap();}
int run_rtc(void){int32_t date=1,alarm=1;if(hex_stm32_rtc_alarm_init(1,0)!=-6 || hex_stm32_rtc_alarm_get(&date,&alarm)!=-6 || date || alarm || hex_stm32_rtc_alarm_get(0,&alarm)!=-2)return 1;if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(context.roots || context.value_roots || context.handles || context.eh_frames)return 3;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 4;if(i && baseline!=stats.allocated_payload_bytes)return 5;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 6;return 0;}
