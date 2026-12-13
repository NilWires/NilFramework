/* Deliberately synthetic logical GPIO/time backend, not an MCU SDK emulator.
 * No network, host file access or native sample execution is permitted. */
#include "nilframework_runtime.h"
#include "nilframework_devices.h"
#include <stdalign.h>
static HaContext context;
alignas(max_align_t) static uint8_t heap[65536];
static int opened[160], modes[160], values[160];
static int64_t now;
#ifdef SAMPLE_BUTTON_MODEL
static int button_edge;
#endif
#ifndef SAMPLE_STRESS_GC
#define SAMPLE_STRESS_GC 1
#endif
volatile int sample_finished, sample_exception, sample_writes, sample_sleeps, sample_open_pins;
volatile int sample_trace_pins[16],sample_trace_values[16],sample_trace_delays[16];
/* A null argv is supplied for Main(string[]); no-argument entries ignore r1. */
extern void ha_entry(HaContext *,HaObject *);
#ifdef SAMPLE_ENTROPY_MODEL
extern int model_entropy_initialize(void);
#endif
void abort(void){__builtin_trap();}
int32_t hex_gpio_count(void){return 160;}
int32_t hex_gpio_supported(int32_t p,int32_t m){return p>=0 && p<160 && m>=0 && m<8;}
int32_t hex_gpio_open(int32_t p,int32_t m){
 if(!hex_gpio_supported(p,m)||opened[p])return -1;opened[p]=1;modes[p]=m;
#ifdef SAMPLE_BUTTON_MODEL
 values[p]=m==2?1:0;
#endif
 return 0;
}
int32_t hex_gpio_close(int32_t p){if(p<0||p>=160||!opened[p])return -1;opened[p]=0;return 0;}
int32_t hex_gpio_mode(int32_t p,int32_t m){if(!hex_gpio_supported(p,m)||!opened[p])return -1;modes[p]=m;return 0;}
int32_t hex_gpio_read(int32_t p){return p<0||p>=160||!opened[p]?-1:values[p];}
int32_t hex_gpio_write(int32_t p,int32_t v){
 if(p<0||p>=160||!opened[p]||modes[p]!=3||(v!=0&&v!=1))return -1;
 if(sample_writes<16){sample_trace_pins[sample_writes]=p;sample_trace_values[sample_writes]=v;}
 sample_writes++;values[p]=v;return 0;
}
int32_t hex_gpio_irq_configure(int32_t p,int32_t mask){if(p<0||p>=160||!opened[p]||mask<0||mask>3)return -1;return 1;}
int32_t hex_gpio_irq_poll_timed(int32_t *p,int32_t *e,int32_t *g,int64_t *t){
#ifdef SAMPLE_BUTTON_MODEL
 if(button_edge<4 && sample_sleeps>button_edge && opened[25]){
  *p=25;*e=(button_edge&1)?1:2;*g=1;*t=now;
  values[25]=(button_edge&1)?1:0;button_edge++;return 1;
 }
#endif
 (void)p;(void)e;(void)g;(void)t;return 0;
}
int32_t hex_gpio_irq_dropped(void){return 0;}
int64_t hex_clock_ticks(void){return now;}
__attribute__((noinline)) void sample_observation_boundary(void){__asm__ volatile("" ::: "memory");}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms<0)return -1;if(sample_sleeps<16)sample_trace_delays[sample_sleeps]=ms;sample_sleeps++;now+=(int64_t)ms*10000;sample_observation_boundary();return 0;}
void run_sample(void){
#ifdef SAMPLE_ENTROPY_MODEL
 if(model_entropy_initialize()!=0){sample_finished=-2;return;}
#endif
 if(ha_context_init(&context,heap,sizeof(heap))!=HA_OK){sample_finished=-1;return;}
 context.stress_gc=SAMPLE_STRESS_GC;ha_entry(&context,NULL);
 for(int p=0;p<160;p++)if(opened[p])sample_open_pins++;
 sample_exception=context.pending_exception?ha_exception_kind(&context):0;
 sample_finished=1;
}
