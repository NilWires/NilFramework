#include "nilframework_stm32_hal.h"
#include "nilframework_stm32_rtc.h"
#if defined(HAL_RTC_MODULE_ENABLED)
static RTC_HandleTypeDef *rtc;
static int error(HAL_StatusTypeDef status){return status==HAL_OK?0:status==HAL_TIMEOUT?-7:-8;}
int hex_stm32_rtc_alarm_init(uint32_t version,void *handle){if(rtc)return -3;if(version!=1 || !handle)return -2;RTC_HandleTypeDef *next=(RTC_HandleTypeDef*)handle;if(next->Instance!=RTC || next->State!=HAL_RTC_STATE_READY || next->Init.HourFormat!=RTC_HOURFORMAT_24)return -2;rtc=next;return 0;}
int32_t hex_stm32_rtc_alarm_set(int32_t day,int32_t hour,int32_t minute,int32_t second){if(!rtc)return -6;if(day<1 || day>31 || hour<0 || hour>23 || minute<0 || minute>59 || second<0 || second>59)return -2;if(rtc->State!=HAL_RTC_STATE_READY)return -3;RTC_AlarmTypeDef alarm={0};alarm.Alarm=RTC_ALARM_A;alarm.AlarmMask=RTC_ALARMMASK_NONE;alarm.AlarmSubSecondMask=RTC_ALARMSUBSECONDMASK_ALL;alarm.AlarmDateWeekDaySel=RTC_ALARMDATEWEEKDAYSEL_DATE;alarm.AlarmDateWeekDay=(uint8_t)day;alarm.AlarmTime.Hours=(uint8_t)hour;alarm.AlarmTime.Minutes=(uint8_t)minute;alarm.AlarmTime.Seconds=(uint8_t)second;alarm.AlarmTime.DayLightSaving=RTC_DAYLIGHTSAVING_NONE;alarm.AlarmTime.StoreOperation=RTC_STOREOPERATION_RESET;return error(HAL_RTC_SetAlarm_IT(rtc,&alarm,RTC_FORMAT_BIN));}
int32_t hex_stm32_rtc_alarm_get(int32_t *calendar,int32_t *value){if(!calendar || !value)return -2;*calendar=*value=0;if(!rtc)return -6;if(rtc->State!=HAL_RTC_STATE_READY)return -3;RTC_AlarmTypeDef alarm={0};RTC_TimeTypeDef time={0};RTC_DateTypeDef date={0};int e=error(HAL_RTC_GetAlarm(rtc,&alarm,RTC_ALARM_A,RTC_FORMAT_BIN));if(e<0)return e;if(alarm.AlarmDateWeekDaySel!=RTC_ALARMDATEWEEKDAYSEL_DATE || alarm.AlarmMask!=RTC_ALARMMASK_NONE)return -6;
 /* STM32 shadow calendar registers must be released by a date read following
    the time read, even though only the current date is needed for projection. */
 e=error(HAL_RTC_GetTime(rtc,&time,RTC_FORMAT_BIN));if(e<0)return e;e=error(HAL_RTC_GetDate(rtc,&date,RTC_FORMAT_BIN));if(e<0)return e;
 if(date.Month<1 || date.Month>12 || date.Date<1 || date.Date>31 || alarm.AlarmDateWeekDay<1 || alarm.AlarmDateWeekDay>31 || alarm.AlarmTime.Hours>23 || alarm.AlarmTime.Minutes>59 || alarm.AlarmTime.Seconds>59)return -8;
 *calendar=((2000+(int)date.Year)<<16)|((int)date.Month<<8)|date.Date;*value=((int)alarm.AlarmDateWeekDay<<24)|((int)alarm.AlarmTime.Hours<<16)|((int)alarm.AlarmTime.Minutes<<8)|alarm.AlarmTime.Seconds;return 0;}
#else
int hex_stm32_rtc_alarm_init(uint32_t version,void *rtc){(void)version;(void)rtc;return -6;}
int32_t hex_stm32_rtc_alarm_set(int32_t day,int32_t hour,int32_t minute,int32_t second){(void)day;(void)hour;(void)minute;(void)second;return -6;}
int32_t hex_stm32_rtc_alarm_get(int32_t *calendar,int32_t *alarm){if(!calendar || !alarm)return -2;*calendar=*alarm=0;return -6;}
#endif
