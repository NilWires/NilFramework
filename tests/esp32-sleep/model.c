#include <stdbool.h>
#include "esp_sleep.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
static int status,calls;static uint64_t microseconds;
void sleep_model_status(int value){status=value;}uint64_t sleep_model_time(void){return microseconds;}int sleep_model_calls(void){return calls;}
esp_err_t esp_sleep_enable_timer_wakeup(uint64_t value){calls++;microseconds=value;return status;}
esp_sleep_wakeup_cause_t esp_sleep_get_wakeup_cause(void){return (esp_sleep_wakeup_cause_t)status;}
esp_err_t esp_light_sleep_start(void){calls++;return status;}
volatile int sleep_model_deep,sleep_model_finished,sleep_model_error;
__attribute__((noinline))void sleep_model_boundary(void){__asm__ volatile("" ::: "memory");}
#if defined(SLEEP_ORIGINAL)
extern int sleep_original_verify(void);
#endif
void esp_deep_sleep_start(void){sleep_model_deep=1;if(microseconds!=10000000 || status!=0)sleep_model_error=1;
#if defined(SLEEP_ORIGINAL)
 if(sleep_original_verify())sleep_model_error=1;
#endif
 sleep_model_boundary();for(;;)__asm__ volatile("" ::: "memory");}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
void abort(void){__builtin_trap();}
int run_sleep(void){if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=1;size_t baseline=0;for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(context.roots || context.value_roots || context.handles || context.eh_frames)return 2;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 3;if(i && baseline!=stats.allocated_payload_bytes)return 4;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 5;return 0;}
int run_deep_sleep(void){if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=1;int n=ha_entry(&context);sleep_model_finished=1;sleep_model_error=context.pending_exception!=0;return n;}
