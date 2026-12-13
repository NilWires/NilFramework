#include "driver/i2c_slave.h"
typedef struct {int active,port;void *arg;i2c_slave_event_callbacks_t callbacks;} Model;
static Model models[2];
static unsigned faults;
static uint8_t tx[256];
static int tx_count,scheduled,polls;
static int automatic;
volatile int slave_peer_commands,slave_peer_replies,slave_peer_bad;
__attribute__((noinline)) void slave_peer_boundary(void){__asm__ volatile("" ::: "memory");}
void slave_model_peer_start(void){automatic=1;scheduled=0x22;polls=2;slave_peer_commands=slave_peer_replies=slave_peer_bad=0;}
static int fault(int id){unsigned mask=1u<<id;int yes=(faults&mask)!=0;faults&=~mask;return yes;}
void slave_model_fault(int id){faults|=1u<<id;}
int slave_model_active(void){return models[0].active+models[1].active;}
int slave_model_tx_count(void){return tx_count;}
int slave_model_tx_byte(int n){return n>=0&&n<tx_count?tx[n]:-1;}
void slave_model_inject(int first,int count){
 uint8_t bytes[300];if(count<0 || count>300)__builtin_trap();for(int i=0;i<count;i++)bytes[i]=(uint8_t)(first+i);
 i2c_slave_rx_done_event_data_t event={.buffer=bytes,.length=(uint32_t)count};
 for(int i=0;i<2;i++)if(models[i].active&&models[i].callbacks.on_receive)models[i].callbacks.on_receive(&models[i],&event,models[i].arg);
 /* Stack storage dies here; the production callback must have copied it. */
}
void slave_model_schedule(int value,int wait){scheduled=value;polls=wait;}
void slave_model_tick(void){if(automatic&&slave_peer_replies==3){slave_peer_boundary();return;}if(polls>0&&--polls==0){slave_model_inject(scheduled,1);if(automatic)slave_peer_commands++;}}
int i2c_new_slave_device(const i2c_slave_config_t *config,void **out){
 *out=0;if(fault(1))return ESP_ERR_TIMEOUT;
 if(config->i2c_port<0||config->i2c_port>=2||config->slave_addr<8||config->slave_addr>119||config->send_buf_depth!=256||config->receive_buf_depth!=256)return ESP_ERR_INVALID_STATE;
 Model *s=&models[config->i2c_port];if(s->active)return ESP_ERR_INVALID_STATE;
 *s=(Model){.active=1,.port=config->i2c_port};*out=s;tx_count=0;polls=automatic?2:0;return ESP_OK;
}
int i2c_slave_register_event_callbacks(void *handle,const i2c_slave_event_callbacks_t *callbacks,void *arg){Model *s=handle;s->callbacks=*callbacks;s->arg=arg;return fault(2)?ESP_ERR_TIMEOUT:ESP_OK;}
int i2c_del_slave_device(void *handle){if(fault(3))return ESP_ERR_TIMEOUT;Model *s=handle;*s=(Model){0};polls=0;return ESP_OK;}
int i2c_slave_write(void *handle,const uint8_t *data,uint32_t size,uint32_t *written,int timeout){
 Model *s=handle;(void)timeout;*written=0;if(!s->active)return ESP_ERR_INVALID_STATE;if(fault(4))return ESP_ERR_TIMEOUT;
 if(timeout<0 || timeout>1000)__builtin_trap(); /* service must bound tick conversions */
 uint32_t count=size>256?256:size;if(fault(5)&&count)count--;for(uint32_t i=0;i<count;i++)tx[i]=data[i];tx_count=(int)count;*written=fault(6)?size+1:count;
 if(automatic){if(count!=2||data[0]!=0xbe||data[1]!=0xef){slave_peer_bad=1;return ESP_ERR_INVALID_RESPONSE;}slave_peer_replies++;scheduled=0x22;polls=2;}
 return ESP_OK;
}
