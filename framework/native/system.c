#include "nilframework_system.h"
#include <stddef.h>
#define MAX_TICKS INT64_C(3155378975999999999)
static HexSystemOps ops;
static void *state;
static int ready, reason, wd_state, wd_timeout, wd_pause;
static int owner(void) {
  return !ready ? SX_UNSUPPORTED : ops.owner(state) == 1 ? 0 : SX_BUSY;
}
int hex_system_init(const HexSystemConfig *c) {
  if (!c || c->version != 1 || !c->ops || !c->ops->owner ||
      !c->ops->reset_reason)
    return SX_ARGUMENT;
  const HexSystemOps *o = c->ops;
  if ((o->clock_read != NULL) != (o->clock_write != NULL) ||
      (o->watchdog_start != NULL) != (o->watchdog_feed != NULL) ||
      (o->watchdog_start != NULL) != (o->watchdog_validate != NULL))
    return SX_ARGUMENT;
  if (o->owner(c->state) != 1)
    return SX_BUSY;
  if (ready) {
    return state == c->state && ops.owner == o->owner &&
                   ops.clock_read == o->clock_read &&
                   ops.clock_write == o->clock_write &&
                   ops.watchdog_start == o->watchdog_start &&
                   ops.watchdog_feed == o->watchdog_feed &&
                   ops.watchdog_validate == o->watchdog_validate &&
                   ops.reset_reason == o->reset_reason &&
                   ops.reboot == o->reboot
               ? 0
               : SX_BUSY;
  }
  int r = o->reset_reason(c->state);
  if (r < 0)
    return r;
  ops = *o;
  state = c->state;
  reason = r;
  ready = 1;
  return 0;
}
int32_t hex_system_capabilities(void) {
  if (!ready)
    return 0;
  int e = owner();
  return e < 0 ? e
               : (ops.clock_read ? HX_SYS_CLOCK : 0) |
                     (ops.watchdog_start ? HX_SYS_WATCHDOG : 0) |
                     (ops.reboot ? HX_SYS_REBOOT : 0);
}
int32_t hex_system_clock_get(int64_t *t) {
  int e = owner();
  if (e < 0)
    return e;
  if (!t)
    return SX_ARGUMENT;
  if (!ops.clock_read)
    return SX_UNSUPPORTED;
  int64_t value = 0;
  e = ops.clock_read(state, &value);
  if (e < 0)
    return e;
  if (value < 0 || value > MAX_TICKS)
    return SX_IO;
  *t = value;
  return 0;
}
int32_t hex_system_clock_set(int64_t t) {
  int e = owner();
  if (e < 0)
    return e;
  if (t < 0 || t > MAX_TICKS)
    return SX_ARGUMENT;
  return ops.clock_write ? ops.clock_write(state, t) : SX_UNSUPPORTED;
}
int32_t hex_system_watchdog_start(int32_t ms, int32_t pause) {
  int e = owner();
  if (e < 0)
    return e;
  if (ms <= 0 || pause < 0 || pause > 1)
    return SX_ARGUMENT;
  if (!ops.watchdog_start)
    return SX_UNSUPPORTED;
  if (wd_state)
    return wd_state == 1 && ms == wd_timeout && pause == wd_pause ? 0
           : wd_state == 2                                        ? SX_IO
                                                                  : SX_BUSY;
  e = ops.watchdog_validate(state, ms, pause);
  if (e < 0)
    return e;
  /* HAL init may start an irreversible watchdog before returning a timeout. */
  wd_state = 2;
  wd_timeout = ms;
  wd_pause = pause;
  e = ops.watchdog_start(state, ms, pause);
  if (!e)
    wd_state = 1;
  return e;
}
int32_t hex_system_watchdog_feed(void) {
  int e = owner();
  if (e < 0)
    return e;
  if (!wd_state)
    return SX_ARGUMENT;
  return ops.watchdog_feed(state);
}
int32_t hex_system_watchdog_state(void) {
  if (!ready)
    return 0;
  int e = owner();
  return e < 0 ? e : wd_state;
}
int32_t hex_system_reset_reason(void) {
  int e = owner();
  return e < 0 ? e : reason;
}
int32_t hex_system_reboot(void) {
  int e = owner();
  if (e < 0)
    return e;
  if (!ops.reboot)
    return SX_UNSUPPORTED;
  ops.reboot(state);
  return SX_IO;
}
static int leap(int y) { return y % 4 == 0 && (y % 100 != 0 || y % 400 == 0); }
static int days(int y, int m) {
  static const uint8_t n[] = {31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31};
  return n[m - 1] + (m == 2 && leap(y));
}
int64_t hex_system_ticks(int y, int m, int d, int h, int min, int sec) {
  if (y < 1 || y > 9999 || m < 1 || m > 12 || d < 1 || d > days(y, m) ||
      h < 0 || h > 23 || min < 0 || min > 59 || sec < 0 || sec > 59)
    return -1;
  int64_t prev = y - 1,
          total = prev * 365 + prev / 4 - prev / 100 + prev / 400 + d - 1;
  for (int i = 1; i < m; i++)
    total += days(y, i);
  return ((total * 24 + h) * 60 + min) * INT64_C(600000000) +
         sec * INT64_C(10000000);
}
int hex_system_date(int64_t t, int *y, int *m, int *d, int *h, int *min,
                    int *sec) {
  if (t < 0 || t > MAX_TICKS || !y || !m || !d || !h || !min || !sec)
    return SX_ARGUMENT;
  int n = (int)(t / INT64_C(864000000000));
  int a = n / 146097;
  n %= 146097;
  int b = n / 36524;
  if (b == 4)
    b = 3;
  n -= b * 36524;
  int c = n / 1461;
  n %= 1461;
  int q = n / 365;
  if (q == 4)
    q = 3;
  n -= q * 365;
  *y = a * 400 + b * 100 + c * 4 + q + 1;
  *m = 1;
  while (n >= days(*y, *m)) {
    n -= days(*y, *m);
    (*m)++;
  }
  *d = n + 1;
  *h = (int)(t / INT64_C(36000000000) % 24);
  *min = (int)(t / INT64_C(600000000) % 60);
  *sec = (int)(t / INT64_C(10000000) % 60);
  return 0;
}
