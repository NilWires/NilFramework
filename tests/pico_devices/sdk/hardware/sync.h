#ifndef MOCK_SYNC_H
#define MOCK_SYNC_H
#include <stdint.h>
static inline void __dmb(void) {}
uint32_t save_and_disable_interrupts(void);
void restore_interrupts(uint32_t value);
#endif
