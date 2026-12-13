#include "nilframework_i2s.h"
#include <limits.h>
enum {
  ARG = -2,
  BUSY = -3,
  HANDLE = -4,
  UNSUPPORTED = -6,
  IO = -8,
  LIMIT = -9,
  CLEANUP = -11
};
typedef struct {
  int token, bus, mode, frame, poison, closing, quarantine;
  uintptr_t handle;
} Slot;
static Slot slots[2];
static HexI2sOps ops;
static int ready, serial;
int hex_i2s_init(uint32_t version, const HexI2sOps *value) {
  if (ready)
    return BUSY;
  if (version != 1 || !value || value->capacity < 0 || value->capacity > 2 ||
      !value->open || !value->transfer || !value->close)
    return ARG;
  ops = *value;
  ready = 1;
  return 0;
}
static Slot *find(int token) {
  for (int i = 0; i < 2; i++)
    if (token > 0 && slots[i].token == token)
      return &slots[i];
  return 0;
}
static int close_slot(Slot *slot) {
  slot->closing = 1;
  int result = ops.close(slot->handle);
  if (result != 0)
    return result < 0 ? result : IO;
  *slot = (Slot){0};
  return 0;
}
int32_t hex_i2s_open(int32_t bus, int32_t rate, int32_t mode, int32_t bits,
                     int32_t channels, int32_t format, int32_t buffer_bytes) {
  if (bus < 1 || bus > 255 || rate < 1 || (unsigned)mode > 127 ||
      ((mode & 3) != 1 && (mode & 3) != 2) || !(mode & 12) ||
      (bits != 8 && bits != 16 && bits != 24 && bits != 32) || channels < 0 ||
      channels > 4 ||
      (format != 1 && format != 3 && format != 4 && format != 12) ||
      buffer_bytes < 1 || buffer_bytes > 65536)
    return ARG;
  if (!ready || !ops.capacity)
    return UNSUPPORTED;
  for (int i = 0; i < 2; i++)
    if (slots[i].quarantine && close_slot(&slots[i]) < 0)
      return CLEANUP;
  if (serial == INT_MAX)
    return LIMIT;
  Slot *free = 0;
  int count = 0;
  for (int i = 0; i < 2; i++) {
    if (slots[i].token) {
      count++;
      if (slots[i].bus == bus)
        return BUSY;
    } else if (!free)
      free = &slots[i];
  }
  if (!free || count >= ops.capacity)
    return LIMIT;
  HexI2sSettings settings = {bus,      rate,   mode,        bits,
                             channels, format, buffer_bytes};
  uintptr_t handle = 0;
  int frame = 0, result = ops.open(&settings, &handle, &frame);
  if (result > 0 || (result == 0 && (!handle || frame < 1 || frame > 8)))
    result = IO;
  if (result < 0) {
    if (handle) {
      *free = (Slot){
          .token = ++serial, .bus = bus, .handle = handle, .quarantine = 1};
      if (close_slot(free) < 0)
        return CLEANUP;
    }
    return result;
  }
  *free = (Slot){.token = ++serial,
                 .bus = bus,
                 .mode = mode,
                 .frame = frame,
                 .handle = handle};
  return free->token;
}
int32_t hex_i2s_transfer(int32_t token, int32_t read, uint8_t *buffer,
                         int32_t capacity, int32_t offset, int32_t length) {
  if ((read != 0 && read != 1) || capacity < 0 || offset < 0 ||
      offset > capacity || length < 0 || length > capacity - offset ||
      (!buffer && capacity))
    return ARG;
  Slot *slot = find(token);
  if (!slot || slot->closing || slot->quarantine || slot->poison)
    return HANDLE;
  if (!(slot->mode & (read ? 8 : 4)) || length % slot->frame)
    return ARG;
  if (!length)
    return 0;
  int count = 0, result = ops.transfer(slot->handle, read, buffer + offset,
                                       length, &count);
  if (result != 0 || count != length) {
    slot->poison = 1;
    return result < 0 ? result : IO;
  }
  return 0;
}
int32_t hex_i2s_close(int32_t token) {
  Slot *slot = find(token);
  return slot ? close_slot(slot) : HANDLE;
}
int32_t hex_i2s_function(int32_t function, int32_t pin, int32_t write) {
  int bus = (function >> 8) & 255, signal = function & 255;
  if ((unsigned)function >> 16 != 6 || bus < 1 || signal > 4 ||
      (write != 0 && write != 1) || (write && (pin < 0 || pin > 255)))
    return ARG;
  if (!ready || !ops.capacity || !ops.route)
    return UNSUPPORTED;
  if (write)
    for (int i = 0; i < 2; i++)
      if (slots[i].token && slots[i].bus == bus)
        return BUSY;
  int result = ops.route(bus, signal, pin, write);
  if (write)
    return result <= 0 ? result : IO;
  return result >= -1 && result <= 255 ? result : result < 0 ? result : IO;
}
