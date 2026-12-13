#include "esp_system.h"
#include "esp_task_wdt.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "nilframework_platform.h"
#include "nilframework_system.h"
#include "sys/time.h"
#if !defined(NILFRAMEWORK_ESP32)
#error Wrong system backend
#endif
typedef struct {
  TaskHandle_t owner;
  esp_task_wdt_user_handle_t user;
  int valid, initialized, driver;
} State;
static State state;
static int owned(void *s) {
  State *p = s;
  return !xPortInIsrContext() && xTaskGetCurrentTaskHandle() == p->owner;
}
static int read_clock(void *s, int64_t *t) {
  State *p = s;
  struct timeval v;
  if (!p->valid || gettimeofday(&v, 0) || v.tv_sec < 0 ||
      v.tv_sec > INT64_C(253402300799) || v.tv_usec < 0 || v.tv_usec >= 1000000)
    return SX_IO;
  *t = (int64_t)v.tv_sec * INT64_C(10000000) + (int64_t)v.tv_usec * 10 +
       INT64_C(621355968000000000);
  return 0;
}
static int write_clock(void *s, int64_t t) {
  if (t < INT64_C(621355968000000000))
    return SX_UNSUPPORTED;
  int64_t unix_ticks = t - INT64_C(621355968000000000);
  struct timeval v = {.tv_sec = unix_ticks / 10000000,
                      .tv_usec = unix_ticks % 10000000 / 10};
  if ((int64_t)v.tv_sec != unix_ticks / 10000000)
    return SX_UNSUPPORTED;
  if (settimeofday(&v, 0))
    return SX_IO;
  ((State *)s)->valid = 1;
  return 0;
}
static int validate_wd(void *s, int ms, int pause) {
  (void)s;
  if (pause || ms <= 0)
    return SX_UNSUPPORTED;
  return esp_task_wdt_status(NULL) == ESP_ERR_INVALID_STATE ? 0 : SX_BUSY;
}
static int start_wd(void *s, int ms, int pause) {
  (void)pause;
  State *p = s;
  esp_task_wdt_config_t c = {
      .timeout_ms = (uint32_t)ms, .idle_core_mask = 0, .trigger_panic = true};
  if (esp_task_wdt_init(&c) != ESP_OK)
    return SX_IO;
  p->driver = 1;
  if (esp_task_wdt_add_user("NilFramework", &p->user) !=
      ESP_OK) { /* Conservative indeterminate state: don't steal/deinit a shared
                   SDK facility. */
    return SX_IO;
  }
  return 0;
}
static int feed_wd(void *s) {
  State *p = s;
  return p->user && esp_task_wdt_reset_user(p->user) == ESP_OK ? 0 : SX_IO;
}
static int reset_reason(void *s) {
  (void)s;
  switch (esp_reset_reason()) {
  case ESP_RST_POWERON:
    return HX_RESET_POWER_ON;
  case ESP_RST_EXT:
    return HX_RESET_EXTERNAL;
  case ESP_RST_SW:
    return HX_RESET_SOFTWARE;
  case ESP_RST_PANIC:
    return HX_RESET_FAULT;
  case ESP_RST_INT_WDT:
  case ESP_RST_TASK_WDT:
  case ESP_RST_WDT:
    return HX_RESET_WATCHDOG;
  case ESP_RST_BROWNOUT:
    return HX_RESET_BROWNOUT;
  case ESP_RST_DEEPSLEEP:
    return HX_RESET_SLEEP;
  default:
    return HX_RESET_UNKNOWN;
  }
}
static void reboot(void *s) {
  (void)s;
  esp_restart();
}
int hex_esp32_system_init(int known_valid) {
  if (known_valid < 0 || known_valid > 1 || xPortInIsrContext())
    return SX_ARGUMENT;
  if (!state.initialized) {
    state.owner = xTaskGetCurrentTaskHandle();
    state.valid = known_valid;
  }
  static const HexSystemOps ops = {owned,        read_clock, write_clock,
                                   validate_wd,  start_wd,   feed_wd,
                                   reset_reason, reboot};
  HexSystemConfig c = {1, &ops, &state};
  int e = hex_system_init(&c);
  if (!e)
    state.initialized = 1;
  return e;
}
