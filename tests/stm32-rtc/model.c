#include "nilframework_stm32_hal.h"
#include "nilframework_stm32_rtc.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
uint32_t SystemCoreClock=16000000;
static RTC_HandleTypeDef handle;static int initialized,errors,sleeps;
static int64_t ticks;
volatile int rtc_model_fault_mode;
static uint32_t bcd(int value){return (uint32_t)((value/10)*16+value%10);}
void rtc_model_calendar(int year,int month,int day){RTC->DR=(bcd(year-2000)<<16)|(4u<<13)|(bcd(month)<<8)|bcd(day);RTC->TR=0;RTC->ISR|=RTC_ISR_ALRAWF;}
void rtc_model_fault(int value){rtc_model_fault_mode=value;handle.Lock=value==1?HAL_LOCKED:HAL_UNLOCKED;handle.State=HAL_RTC_STATE_READY;RTC->ISR=value==2?0:RTC_ISR_ALRAWF;RTC->ALRMAR&=~RTC_ALRMAR_WDSEL;if(value==3)RTC->ALRMAR|=RTC_ALRMAR_WDSEL;}
uint32_t rtc_model_alarm_bits(void){return RTC->ALRMAR;}
uint32_t HAL_GetTick(void){return 0;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms!=2000)errors++;sleeps++;ticks+=(int64_t)ms*10000;return 0;}
int64_t hex_clock_ticks(void){return ticks;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
void abort(void){__builtin_trap();}
int run_rtc(void){if(!initialized){int32_t date=1,time=1;if(hex_stm32_rtc_alarm_get(&date,&time)!=-6 || date || time)return 1;
#ifndef RTC_UNAVAILABLE
 if(hex_stm32_rtc_alarm_init(0,&handle)!=-2 || hex_stm32_rtc_alarm_init(1,0)!=-2 || hex_stm32_rtc_alarm_init(1,&handle)!=-2)return 2;handle.Instance=RTC;handle.State=HAL_RTC_STATE_READY;handle.Init.HourFormat=RTC_HOURFORMAT_12;if(hex_stm32_rtc_alarm_init(1,&handle)!=-2)return 3;handle.Init.HourFormat=RTC_HOURFORMAT_24;if(hex_stm32_rtc_alarm_init(1,&handle) || hex_stm32_rtc_alarm_init(1,&handle)!=-3)return 4;
 if(hex_stm32_rtc_alarm_set(0,0,0,0)!=-2 || hex_stm32_rtc_alarm_set(32,0,0,0)!=-2 || hex_stm32_rtc_alarm_set(1,24,0,0)!=-2 || hex_stm32_rtc_alarm_set(1,0,-1,0)!=-2 || hex_stm32_rtc_alarm_get(0,&time)!=-2)return 5;
#endif
 initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 6;context.stress_gc=1;size_t baseline=0;for(int i=0;i<3;i++){rtc_model_fault(0);rtc_model_calendar(2026,11,19);int before=sleeps;int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;
#ifdef RTC_ORIGINAL
 if(sleeps-before!=1)return 11;
#else
 if(sleeps!=before)return 12;
#endif
 if(errors || context.roots || context.value_roots || context.handles || context.eh_frames)return 7;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 8;if(i && baseline!=stats.allocated_payload_bytes)return 9;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 10;return 0;}
