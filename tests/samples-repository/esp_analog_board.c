/* Exact managed samples, real ESP adapters, deliberately synthetic SDK/time. */
#include "../analog/board.c"
#define vTaskDelay fixture_vTaskDelay
#define i2c_master_transmit fixture_i2c_master_transmit
#define i2c_master_receive fixture_i2c_master_receive
#include "../ports/sdk_model.c"
#undef vTaskDelay
#undef i2c_master_transmit
#undef i2c_master_receive
#include "nilframework_runtime.h"
#include <stdalign.h>
static HaContext context;
alignas(max_align_t) static uint8_t arena[65536];
volatile int sample_finished,sample_exception,sample_sleeps,sample_cleanup;
volatile int sample_delays[202],sample_levels[202],sample_active[202],sample_frequency[202];
volatile int sample_i2c_stage,sample_i2c_reads,sample_i2c_bad;
volatile int sample_master_reads;
#if defined(SAMPLE_COMPONENT)
extern int32_t ha_entry(HaContext *,HaObject *);
#else
extern void ha_entry(HaContext *,HaObject *);
#endif
volatile int sample_component_result,sample_i2c_info_reads;
static int info_request,am_fault;
void model_am_fault(int value){am_fault=value;}
int model_am_reads(void){return sample_i2c_reads;}
void abort(void){__builtin_trap();}
__attribute__((noinline)) void sample_esp_boundary(void){__asm__ volatile("" ::: "memory");}
void vTaskDelay(uint32_t ticks){
 fixture_vTaskDelay(ticks);
 int i=sample_sleeps;
 if(i<202){sample_delays[i]=(int)(ticks*1000/configTICK_RATE_HZ);sample_levels[i]=model_pwm_level(0);sample_active[i]=model_pwm_running(0);sample_frequency[i]=(int)ledc_get_freq(LEDC_LOW_SPEED_MODE,0);sample_sleeps=i+1;}
#if !defined(SAMPLE_COMPONENT)
 if(sample_sleeps==202 || (sample_i2c_reads==3 && ticks*1000/configTICK_RATE_HZ==500) || (sample_master_reads==3 && ticks*1000/configTICK_RATE_HZ==1000))sample_esp_boundary();
#endif
}
int i2c_master_transmit(void *h,const uint8_t *data,size_t size,int timeout){
 int e=fixture_i2c_master_transmit(h,data,size,timeout);if(e)return e;
 if(sample_i2c_stage==0 && size==1 && data[0]==0x22){sample_i2c_stage=100;return ESP_OK;}
 if(sample_i2c_stage==0 && size==1 && data[0]==0){sample_i2c_stage=1;return ESP_OK;}
 if(sample_i2c_stage==1 && size==3 && data[0]==3 && ((data[1]==0 && data[2]==4)||(data[1]==8 && data[2]==7))){info_request=data[1]==8;sample_i2c_stage=2;return ESP_OK;}
 sample_i2c_bad=1;return ESP_ERR_INVALID_RESPONSE;
}
int i2c_master_receive(void *h,uint8_t *data,size_t size,int timeout){
 int e=fixture_i2c_master_receive(h,data,size,timeout);if(e)return e;
 if(sample_i2c_stage==100 && size==2){data[0]=0xbe;data[1]=0xef;sample_master_reads++;sample_i2c_stage=0;return ESP_OK;}
 if(sample_i2c_stage!=2 || size!=(info_request?11u:8u)){sample_i2c_bad=1;return ESP_ERR_INVALID_RESPONSE;}
 /* 50.0% RH, +23.4C; MODBUS CRC of 03 04 01 F4 00 EA = 0x6930. */
 static const uint8_t response[8]={3,4,1,244,0,234,48,105};
 static const uint8_t info[11]={3,7,35,32,7,18,52,86,120,132,176};
 static const uint8_t negative[8]={3,4,1,244,128,15,144,34};
 for(size_t i=0;i<size;i++)data[i]=info_request?info[i]:am_fault==3?negative[i]:response[i];
 if(am_fault==1)data[size-1]^=1;if(am_fault==2)data[0]^=1;am_fault=0;
 if(info_request)sample_i2c_info_reads++;else sample_i2c_reads++;
 sample_i2c_stage=0;return ESP_OK;
}
void run_esp_sample(void){
 if(model_board_init()<0 || ha_context_init(&context,arena,sizeof(arena))!=HA_OK){sample_finished=-1;return;}
 context.stress_gc=1;
#if defined(SAMPLE_COMPONENT)
 sample_component_result=ha_entry(&context,NULL);
#else
 ha_entry(&context,NULL);
#endif
 sample_exception=context.pending_exception?ha_exception_kind(&context):0;
 sample_cleanup=model_board_finish();sample_finished=1;
}
