#ifndef NILFRAMEWORK_PLATFORM_H
#define NILFRAMEWORK_PLATFORM_H
#if (defined(NILFRAMEWORK_RP2354) + defined(NILFRAMEWORK_ESP32) + defined(NILFRAMEWORK_STM32) + defined(NILFRAMEWORK_NRF54L15)) != 1
#error Exactly one NilFramework platform macro is required
#endif
#endif
