#include "nilframework_dac.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
typedef struct {int used,value;} Channel;static Channel channels[16];static int fault,fail_close,errors,initialized,writes;
void dac_model_fault(int n){fault=n;}int dac_model_state(int n){if(n)return writes;int count=0;for(int i=0;i<16;i++)count+=channels[i].used;return count;}
static int count(void){return fault==7?5:1;}static int caps(int i,HexDacInfo *out){if(i)errors++;*out=(HexDacInfo){.controller_id=1,
#ifdef DAC_MANY_CHANNELS
.channels=16,
#else
.channels=2,
#endif
.bits=12};if(fault==6)out->channels=0;return 0;}
static int open_channel(int ordinal,int channel,uintptr_t *out){if(ordinal || channel<0 || channel>=16 || channels[channel].used){errors++;return -8;}*out=0;if(fault==1){fault=0;return -8;}channels[channel].used=1;*out=(uintptr_t)&channels[channel];if(fault==2){fault=0;return -8;}if(fault==3){fault=0;fail_close=1;return -8;}return 0;}
#ifdef DAC_ORIGINAL
volatile int dac_sample_finished,dac_sample_exception,dac_sample_bad,dac_sample_sleeps,dac_sample_writes;
__attribute__((noinline)) void dac_sample_boundary(void){__asm__ volatile("" ::: "memory");}
static int64_t ticks;
int64_t hex_clock_ticks(void){return ticks;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms!=5)dac_sample_bad++;dac_sample_sleeps++;ticks+=(int64_t)ms*10000;return 0;}
int *__errno(void){static int value;return &value;}
#endif
static int write_channel(uintptr_t handle,int value){Channel *c=(Channel*)handle;if(!c->used || value<0 || value>4095)errors++;if(fault==5){fault=0;return -7;}c->value=value;
#ifdef DAC_ORIGINAL
 int phase=writes%128;int expected=phase==64?4095:phase<64?phase*64:(128-phase)*64;if(value!=expected)dac_sample_bad++;
#endif
 writes++;
#ifdef DAC_ORIGINAL
 dac_sample_writes=writes;if(writes==257)dac_sample_boundary();
#endif
 return 0;}
static int close_channel(uintptr_t handle){Channel *c=(Channel*)handle;if(!c->used)errors++;if(fail_close){fail_close=0;return -8;}if(fault==4)return -8;c->used=0;return 0;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
static HaHandle pressure_handles[128];static HaType pressure_types[128];static unsigned pressure_count;
void dac_model_pressure(int32_t budget){if(pressure_count || budget<0 || ha_collect(&context)!=HA_OK)__builtin_trap();for(unsigned i=0;i<128;i++){HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap();if(stats.free_payload_bytes<=(size_t)budget || stats.largest_free_payload_bytes<sizeof(HaObject))return;size_t bytes=stats.free_payload_bytes-(size_t)budget;if(bytes>stats.largest_free_payload_bytes)bytes=stats.largest_free_payload_bytes;if(bytes<sizeof(HaObject))return;pressure_types[i]=(HaType){HA_RUNTIME_ABI,(uint32_t)bytes,0,0,HA_TYPE_FIXED,0,0};HaObject *o=ha_alloc(&context,&pressure_types[i]);if(!o || ha_handle_acquire(&context,&pressure_handles[i],o)!=HA_OK)__builtin_trap();pressure_count++;}__builtin_trap();}
void dac_model_unpressure(void){while(pressure_count)if(ha_handle_release(&context,&pressure_handles[--pressure_count])!=HA_OK)__builtin_trap();if(ha_collect(&context)!=HA_OK)__builtin_trap();}
void abort(void){__builtin_trap();}
int run_dac(void){
#ifndef DAC_UNAVAILABLE
 if(!initialized){HexDacOps ops={count,caps,open_channel,write_channel,close_channel};fault=6;if(hex_dac_init(1,&ops)!=HEX_DAC_ARGUMENT || hex_dac_count()!=0)return 1;fault=7;if(hex_dac_init(1,&ops)!=HEX_DAC_ARGUMENT || hex_dac_count()!=0)return 1;fault=0;if(hex_dac_init(1,&ops) || hex_dac_init(1,&ops)!=HEX_DAC_BUSY)return 1;initialized=1;}
#else
 (void)initialized;(void)count;(void)caps;(void)open_channel;(void)write_channel;(void)close_channel;
#endif
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;
 for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(dac_model_state(0) || errors || fault || fail_close)return 3;if(context.roots || context.value_roots || context.handles || context.eh_frames)return 4;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 5;if(i && baseline!=stats.allocated_payload_bytes)return 6;baseline=stats.allocated_payload_bytes;}
 context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 7;return 0;
}

#ifdef DAC_ORIGINAL
int run_original_dac(void){HexDacOps ops={count,caps,open_channel,write_channel,close_channel};if(hex_dac_init(1,&ops))return 1;if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;int n=ha_entry(&context);dac_sample_finished=1;dac_sample_exception=context.pending_exception!=0;return n;}
#endif
