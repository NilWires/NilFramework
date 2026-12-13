#include "nilframework_stm32_dac.h"
#include "nilframework_dac.h"
#include <stddef.h>
#if !defined(NILFRAMEWORK_STM32)
#error STM32 DAC adapter selected for another platform
#endif
static DAC_HandleTypeDef *unit;static HexStm32DacRoute routes[2];static int route_count,installed;
typedef struct {int leased,touched;} State;static State states[2];
extern void *hex_devices_gpio_port(int pin);
extern int hex_devices_claim_dac(int pin);extern void hex_devices_release_dac(int pin);
static int error(HAL_StatusTypeDef e){return e==HAL_OK?0:e==HAL_BUSY?HEX_DAC_BUSY:e==HAL_TIMEOUT?HEX_DAC_TIMEOUT:HEX_DAC_IO;}
static int controller_count(void){return 1;}
static int capabilities(int ordinal,HexDacInfo *out){if(ordinal)return HEX_DAC_ARGUMENT;*out=(HexDacInfo){1,route_count,12};return 0;}
static int route_valid(const HexStm32DacRoute *r){
 int pin;
 if(r->channel==DAC_CHANNEL_1)pin=4;
#ifdef DAC_CHANNEL_2
 else if(r->channel==DAC_CHANNEL_2)pin=5;
#endif
 else return 0;
 if(r->pin!=pin || hex_devices_gpio_port(pin)!=GPIOA || r->configuration.DAC_Trigger!=DAC_TRIGGER_NONE)return 0;
 if(!IS_DAC_OUTPUT_BUFFER_STATE(r->configuration.DAC_OutputBuffer))return 0;
#if defined(NILFRAMEWORK_STM32_G4)
 if(r->configuration.DAC_Trigger2!=DAC_TRIGGER_NONE || r->configuration.DAC_DMADoubleDataMode!=DISABLE || r->configuration.DAC_SignedFormat!=DISABLE)return 0;
#endif
#if defined(DAC_SAMPLEANDHOLD_DISABLE)
 if(r->configuration.DAC_SampleAndHold!=DAC_SAMPLEANDHOLD_DISABLE)return 0;
#endif
#if defined(DAC_CHIPCONNECT_EXTERNAL)
 if(r->configuration.DAC_ConnectOnChipPeripheral!=DAC_CHIPCONNECT_EXTERNAL)return 0;
#elif defined(DAC_CHIPCONNECT_DISABLE)
 if(r->configuration.DAC_ConnectOnChipPeripheral!=DAC_CHIPCONNECT_DISABLE)return 0;
#endif
 return 1;
}
static uint32_t enable_mask(uint32_t channel){return channel==DAC_CHANNEL_1?DAC_CR_EN1:
#ifdef DAC_CR_EN2
 DAC_CR_EN2;
#else
 0;
#endif
}
static int open_channel(int ordinal,int channel,uintptr_t *handle){
 if(ordinal || channel<0 || channel>=route_count || !route_valid(&routes[channel]))return HEX_DAC_ARGUMENT;
 HexStm32DacRoute *r=&routes[channel];State *s=&states[channel];if(s->leased || (unit->Instance->CR&enable_mask(r->channel)) || unit->State!=HAL_DAC_STATE_READY)return HEX_DAC_BUSY;
 int e=hex_devices_claim_dac(r->pin);if(e<0)return e;s->leased=1;*handle=(uintptr_t)s;
 GPIO_InitTypeDef gpio={.Pin=1u<<(r->pin%16),.Mode=GPIO_MODE_ANALOG,.Pull=GPIO_NOPULL};HAL_GPIO_Init(GPIOA,&gpio);s->touched=1;
 HAL_StatusTypeDef status=HAL_DAC_ConfigChannel(unit,&r->configuration,r->channel);if(status!=HAL_OK)return error(status);
 status=HAL_DAC_SetValue(unit,r->channel,DAC_ALIGN_12B_R,0);if(status!=HAL_OK)return error(status);
 return error(HAL_DAC_Start(unit,r->channel));
}
static int locate(uintptr_t handle){for(int i=0;i<route_count;i++)if(handle==(uintptr_t)&states[i])return i;return -1;}
static int write_channel(uintptr_t handle,int value){int i=locate(handle);if(i<0 || !states[i].leased)return HEX_DAC_HANDLE;return error(HAL_DAC_SetValue(unit,routes[i].channel,DAC_ALIGN_12B_R,(uint32_t)value));}
static int close_channel(uintptr_t handle){int i=locate(handle);if(i<0 || !states[i].leased)return HEX_DAC_HANDLE;State *s=&states[i];if(s->touched){int e=error(HAL_DAC_Stop(unit,routes[i].channel));if(e<0)return e;HAL_GPIO_DeInit(GPIOA,1u<<(routes[i].pin%16));}hex_devices_release_dac(routes[i].pin);*s=(State){0};return 0;}
int hex_stm32_dac_init(const HexStm32DacConfig *config){
 if(installed)return HEX_DAC_BUSY;if(!config || config->version!=1 || !config->instance || !config->routes || config->count<1 || config->count>2 || config->instance->State!=HAL_DAC_STATE_READY)return HEX_DAC_ARGUMENT;
#if defined(DAC1)
 if(config->instance->Instance!=DAC1)return HEX_DAC_UNSUPPORTED;
#elif defined(DAC)
 if(config->instance->Instance!=DAC)return HEX_DAC_UNSUPPORTED;
#else
 return HEX_DAC_UNSUPPORTED;
#endif
 for(int i=0;i<config->count;i++){if(!route_valid(&config->routes[i]))return HEX_DAC_ARGUMENT;for(int j=0;j<i;j++)if(config->routes[i].channel==config->routes[j].channel)return HEX_DAC_ARGUMENT;}
 unit=config->instance;route_count=config->count;for(int i=0;i<route_count;i++)routes[i]=config->routes[i];
 HexDacOps ops={controller_count,capabilities,open_channel,write_channel,close_channel};int e=hex_dac_init(1,&ops);if(e<0)return e;installed=1;return 0;
}
