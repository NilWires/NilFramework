#include "nilframework_runtime.h"
#include "nilframework_system.h"
#include <stdalign.h>
extern int model_system_init(void);
extern void ha_entry(HaContext *,HaObject *);
static HaContext context;
alignas(max_align_t) static uint8_t heap[32768];
void abort(void){__builtin_trap();}
/* Infinite must be rejected in managed code; entering a native wait is a test failure. */
int32_t hex_thread_sleep_ms(int32_t ms){(void)ms;__builtin_trap();}
int run_rtc_sample(void){
 if(model_system_init()<0 || ha_context_init(&context,heap,sizeof(heap))!=HA_OK)return 1;
 context.stress_gc=1;ha_entry(&context,NULL);
 /* The calendar operation must succeed before the separate parking blocker. */
 int64_t ticks=0;
 if(hex_system_clock_get(&ticks)<0 || ticks!=INT64_C(636554100300000000))return 2;
 if(!context.pending_exception || ha_exception_kind(&context)!=HA_EX_NOT_SUPPORTED)return 3;
 if(context.roots || context.value_roots || context.eh_frames || context.handles)return 4;
 return 0;
}
