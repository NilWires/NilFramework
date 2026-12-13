#include "nilframework_platform.h"
#include "nilframework_system.h"
#include "nilframework_stm32_hal.h"
#if !defined(NILFRAMEWORK_STM32)
#error Wrong system backend
#endif
typedef struct {
  RTC_HandleTypeDef *rtc;
  IWDG_HandleTypeDef *wd;
  int backup, initialized;
} State;
static State state;
#define CLOCK_MAGIC UINT32_C(0x48544331)
static int owned(void *s) {
  (void)s;
  return __get_IPSR() == 0;
}
static int read_clock(void *s, int64_t *t) {
  State *p = s;
  if (HAL_RTCEx_BKUPRead(p->rtc, (uint32_t)p->backup) != CLOCK_MAGIC)
    return SX_IO;
  RTC_TimeTypeDef time = {0};
  RTC_DateTypeDef date = {
      0}; /* HAL requires time then date to unlock shadow registers. */
  if (HAL_RTC_GetTime(p->rtc, &time, RTC_FORMAT_BIN) != HAL_OK ||
      HAL_RTC_GetDate(p->rtc, &date, RTC_FORMAT_BIN) != HAL_OK)
    return SX_IO;
  if (date.Year > 99)
    return SX_IO;
  int64_t v = hex_system_ticks(2000 + date.Year, date.Month, date.Date,
                               time.Hours, time.Minutes, time.Seconds);
  if (v < 0)
    return SX_IO;
  *t = v;
  return 0;
}
static int write_clock(void *s, int64_t t) {
  State *p = s;
  int y, m, d, h, min, sec;
  if (hex_system_date(t, &y, &m, &d, &h, &min, &sec) < 0 || y < 2000 ||
      y > 2099)
    return SX_UNSUPPORTED;
  RTC_TimeTypeDef time = {.Hours = (uint8_t)h,
                          .Minutes = (uint8_t)min,
                          .Seconds = (uint8_t)sec,
                          .DayLightSaving = RTC_DAYLIGHTSAVING_NONE,
                          .StoreOperation = RTC_STOREOPERATION_RESET};
  RTC_DateTypeDef date = {.Year = (uint8_t)(y - 2000),
                          .Month = (uint8_t)m,
                          .Date = (uint8_t)d,
                          .WeekDay =
                              (uint8_t)((t / INT64_C(864000000000)) % 7 + 1)};
  HAL_RTCEx_BKUPWrite(p->rtc, (uint32_t)p->backup, 0);
  if (HAL_RTC_SetTime(p->rtc, &time, RTC_FORMAT_BIN) != HAL_OK ||
      HAL_RTC_SetDate(p->rtc, &date, RTC_FORMAT_BIN) != HAL_OK)
    return SX_IO;
  HAL_RTCEx_BKUPWrite(p->rtc, (uint32_t)p->backup, CLOCK_MAGIC);
  return 0;
}
static int validate_wd(void *s, int ms, int pause) {
  State *p = s;
  return !p->wd || pause || ms < 1 || ms > 32768 ? SX_UNSUPPORTED : 0;
}
static int start_wd(void *s, int ms, int pause) {
  (void)pause;
  State *p = s; /* 32 kHz nominal LSI, /256, round timeout upward; real LSI
                   tolerance is board-dependent. */
  uint32_t ticks = ((uint32_t)ms + 7) / 8;
  p->wd->Init.Prescaler = IWDG_PRESCALER_256;
  p->wd->Init.Reload = ticks - 1;
  return HAL_IWDG_Init(p->wd) == HAL_OK ? 0 : SX_IO;
}
static int feed_wd(void *s) {
  State *p = s;
  return HAL_IWDG_Refresh(p->wd) == HAL_OK ? 0 : SX_IO;
}
static int reset_reason(void *s) {
  (void)s;
  int r = 0;
#if defined(RCC_FLAG_PORRST)
  if(__HAL_RCC_GET_FLAG(RCC_FLAG_PORRST))r|=HX_RESET_POWER_ON;
#elif defined(RCC_FLAG_PWRRST)
  if(__HAL_RCC_GET_FLAG(RCC_FLAG_PWRRST))r|=HX_RESET_POWER_ON;
#endif
  if (__HAL_RCC_GET_FLAG(RCC_FLAG_PINRST))
    r |= HX_RESET_EXTERNAL;
  if (__HAL_RCC_GET_FLAG(RCC_FLAG_SFTRST))
    r |= HX_RESET_SOFTWARE;
#if defined(NILFRAMEWORK_STM32_H7)
  if(__HAL_RCC_GET_FLAG(RCC_FLAG_IWDG1RST)||__HAL_RCC_GET_FLAG(RCC_FLAG_WWDG1RST))r|=HX_RESET_WATCHDOG;
#else
  if(__HAL_RCC_GET_FLAG(RCC_FLAG_IWDGRST)||__HAL_RCC_GET_FLAG(RCC_FLAG_WWDGRST))r|=HX_RESET_WATCHDOG;
#endif
#if defined(RCC_FLAG_BORRST)
  if(__HAL_RCC_GET_FLAG(RCC_FLAG_BORRST))r|=HX_RESET_BROWNOUT;
#endif
  return r;
}
static void reboot(void *s) {
  (void)s;
  NVIC_SystemReset();
}
int hex_stm32_system_init(void *rtc, void *wd, int backup) {
  if (!owned(0) || backup < 0 || backup >=
#ifdef RTC_BKP_NUMBER
      RTC_BKP_NUMBER
#else
      20
#endif
)
    return SX_ARGUMENT;
  if (state.initialized &&
      (state.rtc != rtc || state.wd != wd || state.backup != backup))
    return SX_BUSY;
  if (rtc &&
      (((RTC_HandleTypeDef *)rtc)->Init.HourFormat != RTC_HOURFORMAT_24 ||
       !IS_RTC_ALL_INSTANCE(((RTC_HandleTypeDef *)rtc)->Instance)))
    return SX_ARGUMENT;
  if (wd && !IS_IWDG_ALL_INSTANCE(((IWDG_HandleTypeDef *)wd)->Instance))
    return SX_ARGUMENT;
  if (!state.initialized) {
    state.rtc = rtc;
    state.wd = wd;
    state.backup = backup;
  }
  HexSystemOps ops = {
      .owner = owned, .reset_reason = reset_reason, .reboot = reboot};
  if (rtc) {
    ops.clock_read = read_clock;
    ops.clock_write = write_clock;
  }
  if (wd) {
    ops.watchdog_validate = validate_wd;
    ops.watchdog_start = start_wd;
    ops.watchdog_feed = feed_wd;
  }
  HexSystemConfig c = {1, &ops, &state};
  int e = hex_system_init(&c);
  if (!e)
    state.initialized = 1;
  return e;
}
