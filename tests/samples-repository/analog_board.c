#define sleep_ms fixture_sleep_ms
#include "../analog/board.c"
#undef sleep_ms
#include "nilframework_runtime.h"
#include <stdalign.h>
static HaContext sample_context;
alignas(max_align_t) static uint8_t sample_heap[65536];
volatile int sample_sdk_finished,sample_sdk_exception,sample_sdk_sleeps;
volatile int sample_sdk_delay[40],sample_sdk_level[40],sample_sdk_running[40];
volatile int sample_spi_count,sample_spi_fault,sample_spi_bits,sample_spi_cpol,sample_spi_cpha,sample_spi_cs;
volatile int sample_spi_wire[20];
extern void ha_entry(HaContext *,HaObject *);
void abort(void){__builtin_trap();}
/* External symbol is a model observation boundary, not a firmware abort. */
__attribute__((noinline)) void sample_sdk_boundary(void){__asm__ volatile("" ::: "memory");}
void sleep_ms(uint32_t ms){
 fixture_sleep_ms(ms);
 int i=sample_sdk_sleeps;
 if(i<40){sample_sdk_delay[i]=(int)ms;sample_sdk_level[i]=model_output_level(18);sample_sdk_running[i]=model_output_enabled(18);sample_sdk_sleeps=i+1;}
 if(sample_sdk_sleeps==40)sample_sdk_boundary();
}
void run_sdk_sample(void){
 if(model_board_init()<0 || ha_context_init(&sample_context,sample_heap,sizeof(sample_heap))!=HA_OK){sample_sdk_finished=-1;return;}
 sample_context.stress_gc=1;ha_entry(&sample_context,NULL);
 sample_sdk_exception=sample_context.pending_exception?ha_exception_kind(&sample_context):0;
 sample_spi_count=(int)wire_count;sample_spi_fault=fault;sample_spi_bits=(int)last_bits;sample_spi_cpol=(int)last_cpol;sample_spi_cpha=(int)last_cpha;sample_spi_cs=pins[12].value;
 for(unsigned i=0;i<20 && i<wire_count;i++)sample_spi_wire[i]=wire[i];
 sample_sdk_finished=1;
}
