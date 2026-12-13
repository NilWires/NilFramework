#ifndef NILFRAMEWORK_STM32_DAC_H
#define NILFRAMEWORK_STM32_DAC_H
#include "nilframework_stm32_hal.h"
#ifndef HAL_DAC_MODULE_ENABLED
#error Enable the board HAL DAC module before building the DAC adapter
#endif
#ifdef __cplusplus
extern "C" {
#endif
/* DAC1 external PA4/PA5 only, right-aligned 12-bit, immediate untriggered
   writes. BSP owns clocks/MSP, a READY HAL handle and full channel settings.
   The adapter copies settings, configures each claimed pin and starts/stops
   channels individually. No channel may already be enabled by another SDK user.
   GPIO/SPI/I2C/ADC/PWM/UART/DAC share the base port's pin lease registry. */
typedef struct {int pin;uint32_t channel;DAC_ChannelConfTypeDef configuration;} HexStm32DacRoute;
typedef struct {uint32_t version;DAC_HandleTypeDef *instance;const HexStm32DacRoute *routes;int count;} HexStm32DacConfig;
int hex_stm32_dac_init(const HexStm32DacConfig *);
#ifdef __cplusplus
}
#endif
#endif
