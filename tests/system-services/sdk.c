#include "system_sdk.h"
static unsigned faults;
static int enabled = 1, starts, feeds, resets;
static int64_t clock_ticks = INT64_C(621355968000000000), elapsed;
void model_system_fault(int n) { faults |= 1u << n; }
static int fault(int n) {
  unsigned b = 1u << n;
  if (!(faults & b))
    return 0;
  faults &= ~b;
  return 1;
}
void model_system_owner(int value) { enabled = value; }
void model_system_advance(int ms) {
  clock_ticks += (int64_t)ms * 10000;
  elapsed += (int64_t)ms * 10000;
}
int64_t hex_clock_ticks(void) { return elapsed; }
int model_system_count(int field) {
  if (field == 3) {
#if defined(NILFRAMEWORK_RP2354)
    return 0;
#else
    return 1;
#endif
  }
  return field == 0 ? starts : field == 1 ? feeds : resets;
}
#if defined(NILFRAMEWORK_RP2354)
watchdog_hw_t model_watchdog;
uint get_core_num(void) { return enabled ? 0 : 1; }
uint __get_current_exception(void) { return 0; }
void tight_loop_contents(void) {}
void powman_timer_stop(void) {}
void powman_timer_start(void) {}
void powman_timer_set_1khz_tick_source_xosc(void) {}
void powman_timer_set_ms(uint64_t ms) {
  if (fault(1))
    return;
  clock_ticks = (int64_t)ms * 10000 + INT64_C(621355968000000000);
}
uint64_t powman_timer_get_ms(void) {
  return fault(2)
             ? UINT64_MAX
             : (uint64_t)((clock_ticks - INT64_C(621355968000000000)) / 10000);
}
void watchdog_enable(uint32_t ms, bool p) {
  (void)ms;
  (void)p;
  starts++;
  model_watchdog.ctrl = WATCHDOG_CTRL_ENABLE_BITS;
}
void watchdog_update(void) { feeds++; }
void watchdog_reboot(uint32_t pc, uint32_t sp, uint32_t ms) {
  (void)pc;
  (void)sp;
  (void)ms;
  resets++;
}
bool watchdog_caused_reboot(void) { return true; }
bool watchdog_enable_caused_reboot(void) { return true; }
int model_system_init(void) { return hex_rp2354_system_init(0); }
#else
TaskHandle_t xTaskGetCurrentTaskHandle(void) {
  return enabled ? (void *)(uintptr_t)1 : (void *)(uintptr_t)2;
}
int xPortInIsrContext(void) { return 0; }
int esp_task_wdt_status(TaskHandle_t task) {
  (void)task;
  return starts ? ESP_OK : ESP_ERR_INVALID_STATE;
}
int esp_task_wdt_init(const esp_task_wdt_config_t *c) {
  (void)c;
  starts++;
  return fault(3) ? -1 : 0;
}
int esp_task_wdt_add_user(const char *n, esp_task_wdt_user_handle_t *h) {
  (void)n;
  *h = (void *)(uintptr_t)1;
  return 0;
}
int esp_task_wdt_reset_user(esp_task_wdt_user_handle_t h) {
  (void)h;
  feeds++;
  return 0;
}
int esp_reset_reason(void) { return ESP_RST_TASK_WDT; }
void esp_restart(void) { resets++; }
int gettimeofday(struct timeval *v, void *tz) {
  (void)tz;
  if (fault(2))
    return -1;
  int64_t u = clock_ticks - INT64_C(621355968000000000);
  v->tv_sec = u / 10000000;
  v->tv_usec = u % 10000000 / 10;
  return 0;
}
int settimeofday(const struct timeval *v, const void *tz) {
  (void)tz;
  if (fault(1))
    return -1;
  clock_ticks =
      v->tv_sec * 10000000 + v->tv_usec * 10 + INT64_C(621355968000000000);
  return 0;
}
static uint32_t backup;
static RTC_TimeTypeDef tm;
static RTC_DateTypeDef dt;
uint32_t __get_IPSR(void) { return enabled ? 0 : 16; }
uint32_t HAL_RTCEx_BKUPRead(RTC_HandleTypeDef *h, uint32_t r) {
  (void)h;
  (void)r;
  return backup;
}
void HAL_RTCEx_BKUPWrite(RTC_HandleTypeDef *h, uint32_t r, uint32_t v) {
  (void)h;
  (void)r;
  backup = v;
}
int HAL_RTC_GetTime(RTC_HandleTypeDef *h, RTC_TimeTypeDef *t, uint32_t fmt) {
  (void)h;
  (void)fmt;
  if (fault(2))
    return HAL_ERROR;
  int y, m, d, hr, min, sec;
  if (hex_system_date(clock_ticks, &y, &m, &d, &hr, &min, &sec) < 0)
    return HAL_ERROR;
  *t = tm;
  t->Hours = (uint8_t)hr;
  t->Minutes = (uint8_t)min;
  t->Seconds = (uint8_t)sec;
  dt.Year = (uint8_t)(y - 2000);
  dt.Month = (uint8_t)m;
  dt.Date = (uint8_t)d;
  return HAL_OK;
}
int HAL_RTC_GetDate(RTC_HandleTypeDef *h, RTC_DateTypeDef *t, uint32_t f) {
  (void)h;
  (void)f;
  *t = dt;
  return HAL_OK;
}
int HAL_RTC_SetTime(RTC_HandleTypeDef *h, const RTC_TimeTypeDef *t,
                    uint32_t f) {
  (void)h;
  (void)f;
  if (fault(1))
    return HAL_ERROR;
  tm = *t;
  return HAL_OK;
}
int HAL_RTC_SetDate(RTC_HandleTypeDef *h, const RTC_DateTypeDef *d,
                    uint32_t f) {
  (void)h;
  (void)f;
  dt = *d;
  clock_ticks = hex_system_ticks(2000 + d->Year, d->Month, d->Date, tm.Hours,
                                 tm.Minutes, tm.Seconds);
  return HAL_OK;
}
int HAL_IWDG_Init(IWDG_HandleTypeDef *h) {
  (void)h;
  starts++;
  return fault(3) ? HAL_ERROR : HAL_OK;
}
int HAL_IWDG_Refresh(IWDG_HandleTypeDef *h) {
  (void)h;
  feeds++;
  return HAL_OK;
}
void NVIC_SystemReset(void) { resets++; }
int model_system_init(void) {
#if defined(NILFRAMEWORK_ESP32)
  return hex_esp32_system_init(0);
#else
  static RTC_HandleTypeDef rtc = {.Instance = &rtc};
  static IWDG_HandleTypeDef wd = {.Instance = &wd};
  return hex_stm32_system_init(&rtc, &wd, 0);
#endif
}
#endif
