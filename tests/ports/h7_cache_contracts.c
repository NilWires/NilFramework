/* Production async.inc with observable SDK/cache boundaries, not H7 silicon. */
#include "nilframework_port.h"
#include "sdk_model.h"
#define NILFRAMEWORK_STM32_H7 1
#define IS_DMA_STREAM_INSTANCE(p) ((p) != NULL)
#ifndef HX_TEST_NO_DMA_REGION
#define NILFRAMEWORK_STM32_DMA_BEGIN ((uintptr_t)async_slots)
#define NILFRAMEWORK_STM32_DMA_END ((uintptr_t)async_slots + sizeof(async_slots))
#endif
static int clean, prepare, invalidate, bad_alignment;
static void cache_range(uint32_t *p, int n) {
  if ((uintptr_t)p % 32 || n != 512) bad_alignment = 1;
}
static void SCB_CleanDCache_by_Addr(uint32_t *p, int n) {
  cache_range(p,n); clean++;
}
static void SCB_CleanInvalidateDCache_by_Addr(uint32_t *p,int n) {
  cache_range(p,n); prepare++;
}
static void SCB_InvalidateDCache_by_Addr(uint32_t *p,int n) {
  cache_range(p,n); invalidate++;
}
#define __DSB() ((void)0)
typedef struct { SPI_HandleTypeDef *handle; const HxPortConfig *config; int cs,active; } Spi;
static int error(HAL_StatusTypeDef e) { return e==HAL_OK?0:HX_IO; }
static int i2c_fault[HX_BUSES]; /* devices.c state shared with async.inc. */
/* async.inc's H7 recovery dependency: GPIO bus clearing is G0/G4-only. */
static int restore_i2c(const HxPortConfig *config,I2C_HandleTypeDef *handle) {
  (void)config;return error(HAL_I2C_Init(handle));
}
int hx_gpio_write(const HxPortConfig *c,int p,int v) { (void)c;(void)p;(void)v;return 0; }
void hex_stm32_gpio_exti(uint16_t p) { (void)p; }
#include "../../platforms/stm32/async.inc"
#define CHECK(x) do { if(!(x)) return __LINE__; } while(0)
int run_h7_cache(void) {
  clean=prepare=invalidate=bad_alignment=0;
  SPI_HandleTypeDef spi={0};I2C_HandleTypeDef i2c={0};
  model_dma_setup(&spi,&i2c); Spi s={.handle=&spi,.cs=-1};
  HxPortConfig config={0};uint8_t w[]={9,8,7,6},r[4]={0};void *token=NULL;
  int e=hx_async_start(&config,&s,0,0,w,4,r,4,2,8,&token);
#ifdef HX_TEST_NO_DMA_REGION
  CHECK(e==HX_UNSUPPORTED && token==NULL && clean==0 && prepare==0);
  return 0;
#else
  int status,count;
  CHECK(e==0 && token && clean==1 && prepare==1 && invalidate==0);
  CHECK(hx_async_poll(token,&status,&count)==0 && invalidate==0);
  model_step();CHECK(hx_async_poll(token,&status,&count)==1 && status==0 && count==4);
  CHECK(invalidate==1);hx_async_read(token,r,4);for(int i=0;i<4;i++)CHECK(r[i]==w[i]);
  /* An abort request must not invalidate or release live staging. */
  CHECK(hx_async_start(&config,&s,0,0,w,4,r,4,2,8,&token)==0);
  model_hold_abort=1;CHECK(hx_async_cancel(token)==0);
  CHECK(hx_async_poll(token,&status,&count)==0 && invalidate==1);
  model_hold_abort=0;CHECK(hx_async_cancel(token)==0);
  CHECK(hx_async_poll(token,&status,&count)==1 && status==-10 && invalidate==2);
  /* Repeated-start I2C must retain ownership through both phases. The bus
     is registered as in a real board configuration. */
  config.i2c[0].instance=&i2c;
  CHECK(hx_async_start(&config,&i2c,1,0x68,w,1,r,4,0,8,&token)==0);
  model_step();CHECK(hx_async_poll(token,&status,&count)==0 && invalidate==2);
  model_step();CHECK(hx_async_poll(token,&status,&count)==1 && status==1 && count==5);
  CHECK(invalidate==3);hx_async_read(token,r,4);for(int i=0;i<4;i++)CHECK(r[i]==0x40+i);
  /* Partial SDK start failure still aborts and completes cache ownership. */
  model_partial_start=1;
  CHECK(hx_async_start(&config,&s,0,0,w,4,r,4,2,8,&token)==0);
  CHECK(hx_async_poll(token,&status,&count)==1 && status==HX_IO && invalidate==4);
  CHECK(clean==4 && prepare==4 && !bad_alignment);
  for(int i=0;i<4;i++)CHECK(!async_slots[i].used);
  return 0;
#endif
}
