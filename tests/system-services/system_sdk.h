#ifndef SYSTEM_SDK_H
#define SYSTEM_SDK_H
#include "nilframework_system.h"
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#if defined(NILFRAMEWORK_RP2354)
#include "pico/platform.h"
#define WATCHDOG_LOAD_BITS 0xffffffu
#define WATCHDOG_CTRL_ENABLE_BITS 0x40000000u
typedef struct {
  uint32_t ctrl;
} watchdog_hw_t;
extern watchdog_hw_t model_watchdog;
#define watchdog_hw (&model_watchdog)
uint get_core_num(void), __get_current_exception(void);
void tight_loop_contents(void);
void powman_timer_stop(void), powman_timer_start(void),
    powman_timer_set_1khz_tick_source_xosc(void), powman_timer_set_ms(uint64_t);
uint64_t powman_timer_get_ms(void);
void watchdog_enable(uint32_t, bool), watchdog_update(void),
    watchdog_reboot(uint32_t, uint32_t, uint32_t);
bool watchdog_caused_reboot(void), watchdog_enable_caused_reboot(void);
#else
#include "sdk_model.h"
typedef void *TaskHandle_t;
TaskHandle_t xTaskGetCurrentTaskHandle(void);
int xPortInIsrContext(void);
typedef void *esp_task_wdt_user_handle_t;
typedef struct {
  uint32_t timeout_ms, idle_core_mask;
  bool trigger_panic;
} esp_task_wdt_config_t;
int esp_task_wdt_status(TaskHandle_t),
    esp_task_wdt_init(const esp_task_wdt_config_t *),
    esp_task_wdt_add_user(const char *, esp_task_wdt_user_handle_t *),
    esp_task_wdt_reset_user(esp_task_wdt_user_handle_t);
enum {
  ESP_RST_UNKNOWN,
  ESP_RST_POWERON,
  ESP_RST_EXT,
  ESP_RST_SW,
  ESP_RST_PANIC,
  ESP_RST_INT_WDT,
  ESP_RST_TASK_WDT,
  ESP_RST_WDT,
  ESP_RST_DEEPSLEEP,
  ESP_RST_BROWNOUT
};
int esp_reset_reason(void);
void esp_restart(void);
struct timeval {
  int64_t tv_sec, tv_usec;
};
int gettimeofday(struct timeval *, void *),
    settimeofday(const struct timeval *, const void *);
typedef struct {
  uint32_t HourFormat;
} RTC_InitTypeDef;
typedef struct {
  void *Instance;
  RTC_InitTypeDef Init;
} RTC_HandleTypeDef;
typedef struct {
  uint8_t Hours, Minutes, Seconds;
  uint32_t DayLightSaving, StoreOperation;
} RTC_TimeTypeDef;
typedef struct {
  uint8_t Year, Month, Date, WeekDay;
} RTC_DateTypeDef;
typedef struct {
  uint32_t Prescaler, Reload;
} IWDG_InitTypeDef;
typedef struct {
  void *Instance;
  IWDG_InitTypeDef Init;
} IWDG_HandleTypeDef;
#define RTC_FORMAT_BIN 0
#define RTC_HOURFORMAT_24 0
#define RTC_DAYLIGHTSAVING_NONE 0
#define RTC_STOREOPERATION_RESET 0
#define IWDG_PRESCALER_256 6
#define IS_RTC_ALL_INSTANCE(p) ((p) != 0)
#define IS_IWDG_ALL_INSTANCE(p) ((p) != 0)
#define RCC_FLAG_PORRST 1
#define RCC_FLAG_PINRST 2
#define RCC_FLAG_SFTRST 4
#define RCC_FLAG_IWDGRST 8
#define RCC_FLAG_WWDGRST 16
#define RCC_FLAG_BORRST 32
#define __HAL_RCC_GET_FLAG(n) ((n) == RCC_FLAG_IWDGRST)
uint32_t __get_IPSR(void);
uint32_t HAL_RTCEx_BKUPRead(RTC_HandleTypeDef *, uint32_t);
void HAL_RTCEx_BKUPWrite(RTC_HandleTypeDef *, uint32_t, uint32_t);
int HAL_RTC_GetTime(RTC_HandleTypeDef *, RTC_TimeTypeDef *, uint32_t),
    HAL_RTC_GetDate(RTC_HandleTypeDef *, RTC_DateTypeDef *, uint32_t),
    HAL_RTC_SetTime(RTC_HandleTypeDef *, const RTC_TimeTypeDef *, uint32_t),
    HAL_RTC_SetDate(RTC_HandleTypeDef *, const RTC_DateTypeDef *, uint32_t);
int HAL_IWDG_Init(IWDG_HandleTypeDef *), HAL_IWDG_Refresh(IWDG_HandleTypeDef *);
void NVIC_SystemReset(void);
#endif
int model_system_init(void);
void model_system_fault(int), model_system_advance(int),
    model_system_owner(int);
int model_system_count(int);
#endif
