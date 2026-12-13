#include "hardware/powman.h"
#include "hardware/regs/watchdog.h"
#include "hardware/structs/watchdog.h"
#include "hardware/watchdog.h"
#include "nilframework_system.h"
#include "pico/platform.h"
static int valid;
static int owned(void *s) {
  (void)s;
  return get_core_num() == 0 && __get_current_exception() == 0;
}
static int read_clock(void *s, int64_t *t) {
  (void)s;
  if (!valid)
    return SX_IO;
  uint64_t ms = powman_timer_get_ms();
  if (ms > UINT64_C(253402300799999))
    return SX_IO;
  *t = (int64_t)ms * 10000 + INT64_C(621355968000000000);
  return 0;
}
static int write_clock(void *s, int64_t t) {
  (void)s;
  if (t < INT64_C(621355968000000000))
    return SX_UNSUPPORTED;
  powman_timer_stop();
  powman_timer_set_1khz_tick_source_xosc();
  powman_timer_set_ms((uint64_t)((t - INT64_C(621355968000000000)) / 10000));
  powman_timer_start();
  valid = 1;
  return 0;
}
static int validate_wd(void *s, int ms, int pause) {
  (void)s;
  (void)pause;
  if (watchdog_hw->ctrl & WATCHDOG_CTRL_ENABLE_BITS)
    return SX_BUSY;
  return ms > 0 && (uint32_t)ms <= WATCHDOG_LOAD_BITS / 1000 ? 0
                                                             : SX_UNSUPPORTED;
}
static int start_wd(void *s, int ms, int pause) {
  (void)s;
  watchdog_enable((uint32_t)ms, pause != 0);
  return 0;
}
static int feed_wd(void *s) {
  (void)s;
  watchdog_update();
  return 0;
}
static int reset_reason(void *s) {
  (void)s;
  return watchdog_enable_caused_reboot() ? HX_RESET_WATCHDOG
         : watchdog_caused_reboot()      ? HX_RESET_SOFTWARE
                                         : HX_RESET_UNKNOWN;
}
static void reboot(void *s) {
  (void)s;
  watchdog_reboot(0, 0, 0);
#ifndef NILFRAMEWORK_SYSTEM_MODEL_RESET_RETURNS
  for (;;)
    tight_loop_contents();
#endif
}
int hex_rp2354_system_init(int existing_clock_valid) {
  static const HexSystemOps ops = {owned,        read_clock, write_clock,
                                   validate_wd,  start_wd,   feed_wd,
                                   reset_reason, reboot};
  static int initialized;
  if (existing_clock_valid < 0 || existing_clock_valid > 1 || !owned(0))
    return SX_ARGUMENT;
  HexSystemConfig config = {1, &ops, &valid};
  int e = hex_system_init(&config);
  if (!e && !initialized) {
    valid = existing_clock_valid;
    initialized = 1;
  }
  return e;
}
