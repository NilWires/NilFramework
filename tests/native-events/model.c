#include "nilframework_native_events.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
static int locked,kind,errors,initialized;
static uintptr_t guard(int isr){if(locked || (isr!=0 && isr!=1))errors++;locked=1;kind=isr;return 17;}
static void release(uintptr_t key,int isr){if(!locked || key!=17 || kind!=isr)errors++;locked=0;}
static const HexNativeEventOps ops={guard,release};
int event_model_post(int first,uint32_t second){return hex_custom_event_post((uint16_t)first,second,1);}
int64_t hex_clock_ticks(void){return 0;}
int32_t hex_gpio_count(void){return 0;}
int32_t hex_gpio_close(int32_t token){(void)token;return -4;}
int32_t hex_thread_sleep_ms(int32_t ms){return ms<0?-6:0;}
int32_t hex_gpio_irq_poll_timed(int *pin,int *edge,int *generation,int64_t *timestamp){(void)pin;(void)edge;(void)generation;(void)timestamp;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
extern int32_t ha_entry(HaContext *);
static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
#ifndef EVENT_STRESS_GC
#define EVENT_STRESS_GC 1
#endif
void abort(void){__builtin_trap();}
int run_events(void){
#ifndef EVENT_MODEL_UNAVAILABLE
 if(!initialized){if(hex_native_events_init(1,&ops)<0)return 1;initialized=1;}
#else
 (void)ops;(void)initialized;
#endif
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=EVENT_STRESS_GC;size_t baseline=0;
 for(int i=0;i<
#ifdef EVENT_MODEL_ORIGINAL
 1
#else
 3
#endif
 ;i++){
  int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;
#if !defined(EVENT_MODEL_UNAVAILABLE) && !defined(EVENT_MODEL_ORIGINAL)
  if(hex_custom_event_post(0,0,1)!=-4)return 8;
#endif
  if(locked || errors || context.roots || context.value_roots || context.handles || context.eh_frames)return 3;
  if(ha_collect(&context)!=HA_OK)return 4;HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)return 5;
  if(i && baseline!=stats.allocated_payload_bytes)return 6;baseline=stats.allocated_payload_bytes;
 }
#ifdef EVENT_MODEL_ORIGINAL
 /* Original sample intentionally keeps its static subscription for app lifetime. */
 return 0;
#else
 context.statics=NULL;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 7;return 0;
#endif
}
