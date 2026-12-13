#include "nilframework_fault.h"
#include <stddef.h>
#if defined(NILFRAMEWORK_RP2354)
#define RETAINED __attribute__((section(".uninitialized_data.nilframework_fault")))
#define FAULT_CODE __attribute__((section(".time_critical.nilframework_fault")))
#elif defined(NILFRAMEWORK_ESP32)
#include "esp_attr.h"
#define RETAINED RTC_NOINIT_ATTR
#elif defined(__GNUC__)
#define RETAINED __attribute__((section(".noinit.nilframework_fault")))
#else
#define RETAINED
#endif
#ifndef FAULT_CODE
#define FAULT_CODE
#endif
static volatile uint32_t retained[10] RETAINED;
#define MAGIC UINT32_C(0x48465831)
static FAULT_CODE uint32_t crc(const uint32_t *p) {
  uint32_t c = UINT32_MAX;
  for (int i = 0; i < 9; i++)
    for (int j = 0; j < 4; j++) {
      c ^= (p[i] >> (j * 8)) & 255;
      for (int b = 0; b < 8; b++)
        c = (c >> 1) ^ (UINT32_C(0xedb88320) & (0u - (c & 1)));
    }
  return ~c;
}
static FAULT_CODE int snapshot(uint32_t *p) {
  for (int i = 0; i < 10; i++)
    p[i] = retained[i];
  return p[0] == MAGIC && p[1] == 1 && p[2] >= 1 && p[2] <= 4 && p[8] != 0 &&
         p[9] == crc(p);
}
FAULT_CODE void hex_fault_note(int32_t kind, int32_t code, uint32_t pc,
                               uint32_t sp, int64_t ticks) {
  if (kind < 1 || kind > 4 || ticks < 0)
    return;
  uint32_t old[10];
  uint32_t seq = snapshot(old) ? old[8] : 0;
  if (seq != UINT32_MAX)
    seq++;
  uint32_t v[10] = {MAGIC,
                    1,
                    (uint32_t)kind,
                    (uint32_t)code,
                    pc,
                    sp,
                    (uint32_t)(uint64_t)ticks,
                    (uint32_t)((uint64_t)ticks >> 32),
                    seq,
                    0};
  v[9] = crc(v);
  retained[0] = 0;
  for (int i = 1; i < 9; i++)
    retained[i] = v[i];
  retained[9] = v[9];
  retained[0] = MAGIC;
}
FAULT_CODE int32_t hex_fault_read(int32_t *kind, int32_t *code, uint32_t *pc,
                                  uint32_t *sp, int64_t *ticks,
                                  uint32_t *sequence) {
  if (!kind || !code || !pc || !sp || !ticks || !sequence)
    return -2;
  uint32_t v[10];
  if (!snapshot(v))
    return 0;
  *kind = (int32_t)v[2];
  *code = (int32_t)v[3];
  *pc = v[4];
  *sp = v[5];
  *ticks = (int64_t)((uint64_t)v[6] | (uint64_t)v[7] << 32);
  *sequence = v[8];
  return 1;
}
FAULT_CODE void hex_fault_clear(void) {
  retained[0] = 0;
  retained[9] = 0;
}
