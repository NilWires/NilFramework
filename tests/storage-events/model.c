#include "nilframework_storage_events.h"
/* Shared scalar IRQ lock/clock fixture and existing CustomEvent boundary. */
#include "../native-events/model.c"
extern int32_t storage_model_core_open(void);static int captured;
int32_t hex_storage_event_open(void){int token=storage_model_core_open();if(token>0)captured=token;return token;}
int storage_model_post(int volume,int event,int isr){return hex_storage_event_post(volume,event,isr);}
static HaHandle pressure_handles[128];static HaType pressure_types[128];static unsigned pressure_count;
void storage_model_pressure(void){if(pressure_count || ha_collect(&context)!=HA_OK)__builtin_trap();for(unsigned i=0;i<128;i++){HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap();size_t bytes=stats.largest_free_payload_bytes;if(bytes<sizeof(HaObject))return;pressure_types[i]=(HaType){HA_RUNTIME_ABI,(uint32_t)bytes,0,0,HA_TYPE_FIXED,0,0};HaObject *object=ha_alloc(&context,&pressure_types[i]);if(!object || ha_handle_acquire(&context,&pressure_handles[i],object)!=HA_OK)__builtin_trap();pressure_count++;}__builtin_trap();}
void storage_model_unpressure(void){while(pressure_count)if(ha_handle_release(&context,&pressure_handles[--pressure_count])!=HA_OK)__builtin_trap();if(ha_collect(&context)!=HA_OK)__builtin_trap();}
static int pressure_after_poll;
void storage_model_pressure_after_poll(void){pressure_after_poll=1;}
extern int32_t storage_model_core_poll(int32_t,int32_t *,int32_t *);
int32_t hex_storage_event_poll(int32_t token,int32_t *volume,int32_t *kind){int32_t result=storage_model_core_poll(token,volume,kind);if(result==1 && pressure_after_poll){pressure_after_poll=0;storage_model_pressure();}return result;}
#define CHECK(x) do{if(!(x))return __LINE__;}while(0)
static int contracts(void){HexNativeEventOps copy=ops;CHECK(hex_storage_events_init(0,&copy)==-2 && hex_storage_events_init(1,0)==-2);CHECK(hex_storage_events_init(1,&copy)==0);copy.lock=0;int token=storage_model_core_open();CHECK(token>0 && storage_model_core_open()==-3 && hex_storage_events_init(1,&ops)==-3);CHECK(hex_storage_event_post(3,1,0)==-2 && hex_storage_event_post(0,3,0)==-2 && hex_storage_event_post(0,1,2)==-2);int volume,kind;CHECK(hex_storage_event_poll(token,0,&kind)==-2 && hex_storage_event_poll(0,&volume,&kind)==-4);for(int i=0;i<16;i++)CHECK(hex_storage_event_post(i%3,i%2+1,i%2)==1);CHECK(hex_storage_event_post(0,1,1)==-9 && hex_storage_event_dropped()==1);for(int i=0;i<16;i++)CHECK(hex_storage_event_poll(token,&volume,&kind)==1 && volume==i%3 && kind==i%2+1);CHECK(hex_storage_event_poll(token,&volume,&kind)==0 && hex_storage_event_close(token)==0 && hex_storage_event_close(token)==-4);int next=storage_model_core_open();CHECK(next>token && hex_storage_event_poll(token,&volume,&kind)==-4 && hex_storage_event_close(next)==0);CHECK(hex_storage_event_post(0,1,0)==-4 && hex_storage_events_init(1,&ops)==0);return 0;}
int run_storage_events(void){if(!initialized){if(hex_native_events_init(1,&ops)<0)return 1;
#ifndef STORAGE_MODEL_UNAVAILABLE
 int n=contracts();if(n)return 10000+n;
#else
 (void)contracts;
#endif
 initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;
#ifdef STORAGE_MODEL_ORIGINAL
 int repeats=1;
#else
 int repeats=3;
#endif
 for(int i=0;i<repeats;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;
#ifdef STORAGE_MODEL_ORIGINAL
 /* Upstream Main intentionally retains static handlers. Explicit test cleanup. */
 if(hex_storage_event_close(captured)!=0)return 3;
#endif
#ifdef STORAGE_MODEL_UNAVAILABLE
 if(hex_storage_event_post(0,1,0)!=-6)return 4;
#else
 if(hex_storage_event_post(0,1,0)!=-4)return 4;
#endif
 if(hex_custom_event_post(0,0,0)!=-4 || locked || errors || context.roots || context.value_roots || context.handles || context.eh_frames)return 5;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 6;if(i && stats.allocated_payload_bytes!=baseline)return 7;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 8;return 0;}
