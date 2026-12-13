#ifndef NILFRAMEWORK_STM32_RTC_H
#define NILFRAMEWORK_STM32_RTC_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional service v1: BSP supplies a boot-lifetime READY 24-hour RTC handle,
   enabled clocks/write access, EXTI/NVIC and HAL IRQ forwarding. No implicit
   clock/reset/low-power setup; application must serialize RTC configuration.
   Alarm A stores day/hour/minute/second, not a full absolute calendar date. */
int hex_stm32_rtc_alarm_init(uint32_t version,void *rtc);
int32_t hex_stm32_rtc_alarm_set(int32_t day,int32_t hour,int32_t minute,int32_t second);
/* Calendar: year<<16|month<<8|currentDay; alarm: day<<24|hour<<16|minute<<8|second. */
int32_t hex_stm32_rtc_alarm_get(int32_t *calendar,int32_t *alarm);
#ifdef __cplusplus
}
#endif
#endif
