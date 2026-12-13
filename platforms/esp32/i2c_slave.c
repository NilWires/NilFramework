#include "nilframework_port.h"
#include "nilframework_i2c_slave.h"
#include "driver/i2c_slave.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include <limits.h>

#if CONFIG_I2C_ENABLE_SLAVE_DRIVER_VERSION_2 && !CONFIG_I2C_ISR_IRAM_SAFE
enum { SLAVES=2, CAPACITY=256 };
typedef struct {
 i2c_slave_dev_handle_t native;
 int token,bus,quarantine;
 unsigned head,count,overflow;
 uint8_t bytes[CAPACITY];
} Slave;
static Slave devices[SLAVES];
static int serial;
static bool received(i2c_slave_dev_handle_t handle,const i2c_slave_rx_done_event_data_t *event,void *arg){
 (void)handle;Slave *s=arg;uintptr_t lock=hx_irq_lock(1);
 if(!event || (event->length && !event->buffer) || event->length>CAPACITY-s->count)s->overflow=1;
 else for(uint32_t i=0;i<event->length;i++){s->bytes[(s->head+s->count)%CAPACITY]=event->buffer[i];s->count++;}
 hx_irq_unlock(lock,1);return false;
}
static Slave *lookup(int token){for(int i=0;i<SLAVES;i++)if(token>0 && devices[i].token==token && !devices[i].quarantine)return &devices[i];return NULL;}
static int dispose(Slave *s){
 if(s->native && i2c_del_slave_device(s->native)!=ESP_OK)return HX_CLEANUP;
 /* SDK deletion must quiesce callbacks before this slot or its pins are reused. */
 hex_port_i2c_slave_release(s->bus);uintptr_t lock=hx_irq_lock(0);*s=(Slave){0};hx_irq_unlock(lock,0);return 0;
}
int32_t hex_i2c_slave_open(int32_t bus,int32_t address){
 if(bus<0 || address<8 || address>119)return HX_ARGUMENT;
 Slave *s=NULL;
 for(int i=0;i<SLAVES;i++){if(devices[i].quarantine && dispose(&devices[i])<0)return HX_CLEANUP;if(!devices[i].native && !s)s=&devices[i];}
 if(!s || serial==INT_MAX)return HX_LIMIT;
 int slot,sda,scl,e=hex_port_i2c_slave_claim(bus,&slot,&sda,&scl);if(e<0)return e;
 *s=(Slave){.bus=slot};
 i2c_slave_config_t config={.i2c_port=slot,.sda_io_num=sda,.scl_io_num=scl,.clk_source=I2C_CLK_SRC_DEFAULT,.send_buf_depth=CAPACITY,.receive_buf_depth=CAPACITY,.slave_addr=(uint16_t)address,.addr_bit_len=I2C_ADDR_BIT_LEN_7};
 esp_err_t sdk=i2c_new_slave_device(&config,&s->native);
 if(sdk==ESP_OK){i2c_slave_event_callbacks_t callbacks={.on_receive=received};sdk=i2c_slave_register_event_callbacks(s->native,&callbacks,s);}
 if(sdk!=ESP_OK){if(dispose(s)<0){s->quarantine=1;return HX_CLEANUP;}return HX_IO;}
 s->token=++serial;return s->token;
}
int32_t hex_i2c_slave_close(int32_t token){Slave *s=lookup(token);return s?dispose(s):HX_HANDLE;}
static int buffer_valid(const void *buffer,int offset,int count,int timeout){return timeout>= -1 && offset>=0 && count>=0 && offset<=INT_MAX-count && (!count || buffer);}
int32_t hex_i2c_slave_read(int32_t token,uint8_t *buffer,int32_t offset,int32_t count,int32_t timeout){
 Slave *s=lookup(token);if(!s)return HX_HANDLE;if(!buffer_valid(buffer,offset,count,timeout))return HX_ARGUMENT;
 int used=0;int64_t start=esp_timer_get_time(),delta=(int64_t)timeout*1000;
 if(timeout>=0 && start>INT64_MAX-delta)return HX_ARGUMENT;
 while(used<count){
  uintptr_t lock=hx_irq_lock(0);
  if(s->overflow){s->head=s->count=s->overflow=0;hx_irq_unlock(lock,0);return HX_LIMIT;}
  while(s->count && used<count){buffer[offset+used++]=s->bytes[s->head];s->head=(s->head+1)%CAPACITY;s->count--;}
  hx_irq_unlock(lock,0);
  if(used==count || (timeout>=0 && esp_timer_get_time()-start>=delta))break;
  vTaskDelay(1);
 }
 return used;
}
int32_t hex_i2c_slave_write(int32_t token,const uint8_t *buffer,int32_t offset,int32_t count,int32_t timeout){
 Slave *s=lookup(token);if(!s)return HX_HANDLE;if(!buffer_valid(buffer,offset,count,timeout))return HX_ARGUMENT;if(!count)return 0;
 int used=0;int64_t start=esp_timer_get_time(),delta=(int64_t)timeout*1000;
 if(timeout>=0 && start>INT64_MAX-delta)return HX_ARGUMENT;
 do {
  int wait=1000;
  if(timeout>=0){int64_t remaining=delta-(esp_timer_get_time()-start);wait=remaining<=0?0:remaining>=1000000?1000:(int)((remaining+999)/1000);}
  uint32_t written=0;esp_err_t e=i2c_slave_write(s->native,buffer+offset+used,(uint32_t)(count-used),&written,wait);
  if(written>(uint32_t)(count-used))return HX_IO;
  if(e!=ESP_OK && e!=ESP_ERR_TIMEOUT)return HX_IO;
  used+=(int)written;
  if(used==count || timeout==0 || (timeout>=0 && esp_timer_get_time()-start>=delta))return used;
  if(!written)vTaskDelay(1);
 }while(used<count);
 return used;
}
#else
/* V1/IRAM-safe configurations need a different receive lifetime/placement
 * implementation. Advertise absence explicitly, never a successful device. */
int32_t hex_i2c_slave_open(int32_t bus,int32_t address){(void)bus;(void)address;return HX_UNSUPPORTED;}
int32_t hex_i2c_slave_close(int32_t handle){(void)handle;return HX_HANDLE;}
int32_t hex_i2c_slave_read(int32_t h,uint8_t *b,int32_t o,int32_t n,int32_t t){(void)h;(void)b;(void)o;(void)n;(void)t;return HX_HANDLE;}
int32_t hex_i2c_slave_write(int32_t h,const uint8_t *b,int32_t o,int32_t n,int32_t t){(void)h;(void)b;(void)o;(void)n;(void)t;return HX_HANDLE;}
#endif
