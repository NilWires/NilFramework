#ifndef NILFRAMEWORK_STM32_HAL_H
#define NILFRAMEWORK_STM32_HAL_H
#if (defined(NILFRAMEWORK_STM32_G0)+defined(NILFRAMEWORK_STM32_G4)+defined(NILFRAMEWORK_STM32_H7)+defined(NILFRAMEWORK_STM32_F4))>1
#error Select exactly one STM32 family
#endif
#if defined(NILFRAMEWORK_STM32_G0)
#include "stm32g0xx_hal.h"
#define HX_STM32_MODERN 1
#elif defined(NILFRAMEWORK_STM32_G4)
#include "stm32g4xx_hal.h"
#define HX_STM32_MODERN 1
#elif defined(NILFRAMEWORK_STM32_H7)
#include "stm32h7xx_hal.h"
#define HX_STM32_MODERN 1
#else
#include "stm32f4xx_hal.h"
#define HX_STM32_MODERN 0
#endif
#endif
