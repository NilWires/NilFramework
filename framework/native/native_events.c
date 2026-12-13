#include "nilframework_native_events.h"
#include <limits.h>
enum { ARG = -2, BUSY = -3, HANDLE = -4, UNSUPPORTED = -6, LIMIT = -9 };
typedef struct {
  uint16_t first;
  uint32_t second;
} Event;
static Event events[16];
static HexNativeEventOps ops;
static int ready, active, serial, dropped;
static unsigned head, count;
int hex_native_events_init(uint32_t version, const HexNativeEventOps *value) {
  if (active)
    return BUSY;
  if (version != 1 || !value || !value->lock || !value->unlock)
    return ARG;
  ops = *value;
  ready = 1;
  head = count = 0;
  dropped = 0;
  return 0;
}
int32_t hex_custom_event_open(void) {
  if (!ready)
    return UNSUPPORTED;
  uintptr_t guard = ops.lock(0);
  int result;
  if (active)
    result = BUSY;
  else if (serial == INT_MAX)
    result = LIMIT;
  else {
    active = ++serial;
    head = count = 0;
    result = active;
  }
  ops.unlock(guard, 0);
  return result;
}
int32_t hex_custom_event_close(int32_t token) {
  if (!ready)
    return UNSUPPORTED;
  uintptr_t guard = ops.lock(0);
  int result = 0;
  if (token <= 0 || token != active)
    result = HANDLE;
  else {
    active = 0;
    head = count = 0;
  }
  ops.unlock(guard, 0);
  return result;
}
int32_t hex_custom_event_post(uint16_t a, uint32_t b, int isr) {
  if (!ready)
    return UNSUPPORTED;
  if (isr != 0 && isr != 1)
    return ARG;
  uintptr_t guard = ops.lock(isr);
  int result = 1;
  if (!active)
    result = HANDLE;
  else if (count == 16) {
    if (dropped < INT_MAX)
      dropped++;
    result = LIMIT;
  } else {
    unsigned slot = (head + count) % 16;
    events[slot] = (Event){a, b};
    count++;
  }
  ops.unlock(guard, isr);
  return result;
}
int32_t hex_custom_event_poll(int32_t token, int32_t *a, uint32_t *b) {
  if (!ready)
    return UNSUPPORTED;
  if (!a || !b)
    return ARG;
  uintptr_t guard = ops.lock(0);
  int result = 0;
  if (token <= 0 || token != active)
    result = HANDLE;
  else if (count) {
    *a = events[head].first;
    *b = events[head].second;
    head = (head + 1) % 16;
    count--;
    result = 1;
  }
  ops.unlock(guard, 0);
  return result;
}
int32_t hex_custom_event_dropped(void) {
  if (!ready)
    return UNSUPPORTED;
  uintptr_t guard = ops.lock(0);
  int n = dropped;
  ops.unlock(guard, 0);
  return n;
}
