#ifndef NILFRAMEWORK_FAULT_H
#define NILFRAMEWORK_FAULT_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Small retained POD record. No managed pointers, allocation, SDK calls or
   Flash writes. The BSP forwards captured PC/SP using a valid stack, reserves
   the no-init section and defines which resets retain its RAM. A single writer
   must own the record; nested/concurrent faults are not serialized here.
 */
enum {
  HEX_FAULT_MANAGED = 1,
  HEX_FAULT_NATIVE = 2,
  HEX_FAULT_WATCHDOG = 3,
  HEX_FAULT_APPLICATION = 4
};
void hex_fault_note(int32_t kind, int32_t code, uint32_t pc, uint32_t sp,
                    int64_t ticks);
int32_t hex_fault_read(int32_t *kind, int32_t *code, uint32_t *pc, uint32_t *sp,
                       int64_t *ticks, uint32_t *sequence);
void hex_fault_clear(void);
#ifdef __cplusplus
}
#endif
#endif
