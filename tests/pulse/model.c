#include "nilframework_pulse.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
typedef struct {int used,running,polarity,filter,a,b,borrowed;int64_t count,started,offset;} Peer;static Peer peers[8];static int fault,errors,initialized,last_polarity,last_filter;static int64_t ticks;
#ifdef PULSE_LEGACY
extern int pulse_legacy_prepare(void),pulse_legacy_finish(void);
#endif
#ifdef PULSE_LEGACY_ORIGINAL
extern int64_t pulse_legacy_now(void),pulse_legacy_total(int polarity,int64_t now);
extern void pulse_legacy_observe(int reset,int64_t count,int64_t now);
static int64_t legacy_count(Peer *p,int64_t now){return p->running?p->count+pulse_legacy_total(p->polarity,now)-p->offset:p->count;}
#endif
#ifdef PULSE_ORIGINAL
extern int64_t pulse_original_now(void);extern void pulse_original_observe(int pin,int reset,int64_t count,int64_t now);
#endif
void pulse_model_fault(int value){fault=value;}int pulse_model_state(int field){if(field==1)return last_polarity;if(field==2)return last_filter;int count=0;for(int i=0;i<8;i++)count+=peers[i].used;return count;}
void pulse_model_value(int64_t count,int64_t now){for(int i=0;i<8;i++)if(peers[i].used && peers[i].running)peers[i].count=count;ticks=now;}
static int open_counter(int a,int b,uintptr_t *out){if(fault==1){fault=0;return -8;}for(int i=0;i<8;i++)if(!peers[i].used){peers[i]=(Peer){.used=1,.a=a,.b=b};*out=(uintptr_t)&peers[i];if(fault==2 || fault==3){if(fault==2)fault=0;return -8;}return 0;}errors++;return -9;}
#ifdef PULSE_LEGACY
static int open_gpio_counter(int pin,uintptr_t *out){int e=hex_devices_borrow_gpio_input(pin);if(e<0)return e;e=open_counter(pin,-1,out);if(*out)((Peer*)*out)->borrowed=1;else if(hex_devices_release_gpio_input(pin)<0)errors++;return e;}
#endif
static int start_counter(uintptr_t handle,int polarity,int filter){Peer *p=(Peer*)handle;if(!p->used || p->running){errors++;return -8;}p->running=1;p->polarity=last_polarity=polarity;p->filter=last_filter=filter;
#ifdef PULSE_LEGACY_ORIGINAL
 p->offset=pulse_legacy_total(polarity,pulse_legacy_now());
#endif
#ifdef PULSE_ORIGINAL
 p->started=pulse_original_now();if(polarity!=2 || filter!=0)errors++;
#endif
 if(fault==4)return -8;return 0;}
static int stop_counter(uintptr_t handle){Peer *p=(Peer*)handle;if(!p->used || !p->running){errors++;return -8;}
#ifdef PULSE_LEGACY_ORIGINAL
 p->count=legacy_count(p,pulse_legacy_now());
#endif
 p->running=0;return fault==5?-8:0;}
static int read_counter(uintptr_t handle,int reset,HexPulseSnapshot *out){Peer *p=(Peer*)handle;if(!p->used){errors++;return -8;}
#ifdef PULSE_LEGACY_ORIGINAL
 ticks=pulse_legacy_now();p->count=legacy_count(p,ticks);p->offset=pulse_legacy_total(p->polarity,ticks);pulse_legacy_observe(reset,p->count,ticks);
#endif
#ifdef PULSE_ORIGINAL
 ticks=pulse_original_now();int64_t seconds=(ticks-p->started)/10000000;int64_t raw=p->a==26?seconds:seconds%4<=2?seconds%4:4-seconds%4;p->count=raw-p->offset;pulse_original_observe(p->a,reset,p->count,ticks);if(reset)p->offset=raw;
#endif
 *out=(HexPulseSnapshot){p->count,fault==7?-1:ticks};if(reset)p->count=0;return fault==6?-8:0;}
static int close_counter(uintptr_t handle){Peer *p=(Peer*)handle;if(!p->used){errors++;return -8;}if(fault==3 || fault==8)return -8;
#ifdef PULSE_LEGACY
 if(p->borrowed && hex_devices_release_gpio_input(p->a)<0){errors++;return -8;}
#endif
 *p=(Peer){0};return 0;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
static HaHandle pressure_handles[128];static HaType pressure_types[128];static unsigned pressure_count;
void pulse_model_pressure(int32_t budget){if(pressure_count || budget<0 || ha_collect(&context)!=HA_OK)__builtin_trap();for(unsigned i=0;i<128;i++){HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap();if(stats.free_payload_bytes<=(size_t)budget || stats.largest_free_payload_bytes<sizeof(HaObject))return;size_t bytes=stats.free_payload_bytes-(size_t)budget;if(bytes>stats.largest_free_payload_bytes)bytes=stats.largest_free_payload_bytes;if(bytes<sizeof(HaObject))return;pressure_types[i]=(HaType){HA_RUNTIME_ABI,(uint32_t)bytes,0,0,HA_TYPE_FIXED,0,0};HaObject *o=ha_alloc(&context,&pressure_types[i]);if(!o || ha_handle_acquire(&context,&pressure_handles[i],o)!=HA_OK)__builtin_trap();pressure_count++;}__builtin_trap();}
void pulse_model_unpressure(void){while(pressure_count)if(ha_handle_release(&context,&pressure_handles[--pressure_count])!=HA_OK)__builtin_trap();if(ha_collect(&context)!=HA_OK)__builtin_trap();}
void abort(void){__builtin_trap();}
int run_pulse(void){
#ifndef PULSE_UNAVAILABLE
 if(!initialized){HexPulseOps ops={8,open_counter,start_counter,stop_counter,read_counter,close_counter};ops.capacity=9;if(hex_pulse_init(1,&ops)!=-2)return 1;ops.capacity=8;if(hex_pulse_init(0,&ops)!=-2 || hex_pulse_init(1,0)!=-2 || hex_pulse_init(1,&ops) || hex_pulse_init(1,&ops)!=-3)return 1;ops.capacity=0;
#if defined(PULSE_LEGACY) && !defined(PULSE_BORROW_UNAVAILABLE)
 HexPulseGpioOps gpio={open_gpio_counter};if(hex_pulse_gpio_init(0,&gpio)!=-2 || hex_pulse_gpio_init(1,0)!=-2 || hex_pulse_gpio_init(1,&gpio) || hex_pulse_gpio_init(1,&gpio)!=-3)return 1;gpio.open=0;
#elif defined(PULSE_LEGACY)
 (void)open_gpio_counter;
#endif
 initialized=1;}
#else
 (void)initialized;(void)open_counter;(void)start_counter;(void)stop_counter;(void)read_counter;(void)close_counter;
#endif
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;
#ifdef PULSE_LEGACY_ORIGINAL
 int repetitions=1;
#else
 int repetitions=3;
#endif
 for(int i=0;i<repetitions;i++){
#ifdef PULSE_LEGACY
 if(pulse_legacy_prepare()<0)return 7;
#endif
 int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;
#ifdef PULSE_LEGACY
 if(pulse_legacy_finish()<0)return 8;
#endif
 if(pulse_model_state(0) || errors || fault || context.roots || context.value_roots || context.handles || context.eh_frames)return 3;
 HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 4;if(i && baseline!=stats.allocated_payload_bytes)return 5;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 6;return 0;}
