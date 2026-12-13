#include "hardware/flash.h"
#include "hardware/regs/addressmap.h"
#include "nilframework_settings.h"
#include "pico/flash.h"
#include "pico/platform.h"
#include <stddef.h>
#ifndef HEX_SETTINGS_IMAGE_END
extern uint8_t __flash_binary_end[];
#define HEX_SETTINGS_IMAGE_END                                                 \
  ((uintptr_t)__flash_binary_end - (uintptr_t)XIP_BASE)
#endif
typedef struct {
  uint32_t offsets[2];
  int initialized;
} State;
static State state;
static int owner(void *s) {
  (void)s;
  return get_core_num() == 0 && __get_current_exception() == 0;
}
static int open_store(void *s) {
  (void)s;
  return 0;
}
static void close_store(void *s) { (void)s; }
static int range(int bank, int offset, int n) {
  return bank >= 0 && bank < 2 && offset >= 0 && n >= 0 && offset <= 4096 - n;
}
static int read_store(void *s, int bank, int offset, uint8_t *out, int n) {
  State *p = s;
  if (!range(bank, offset, n) || (!out && n))
    return -2;
  const uint8_t *src = (const uint8_t *)((uintptr_t)XIP_BASE +
                                         p->offsets[bank] + (uint32_t)offset);
  for (int i = 0; i < n; i++)
    out[i] = src[i];
  return 0;
}
typedef struct {
  uint32_t offset;
  const uint8_t *data;
  int erase;
} FlashOp;
static void execute(void *arg) {
  FlashOp *p = arg;
  if (p->erase)
    flash_range_erase(p->offset, 4096);
  else
    flash_range_program(p->offset, p->data, 256);
}
static int erase_store(void *s, int bank) {
  State *p = s;
  if (!range(bank, 0, 4096))
    return -2;
  FlashOp op = {p->offsets[bank], NULL, 1};
  return flash_safe_execute(execute, &op, 1000) == 0 ? 0 : -8;
}
static int program(void *s, int bank, int offset, const uint8_t *in, int n) {
  State *p = s;
  if (!range(bank, offset, n) || offset % 256 || n != 256 || !in)
    return -2;
  FlashOp op = {p->offsets[bank] + (uint32_t)offset, in, 0};
  return flash_safe_execute(execute, &op, 1000) == 0 ? 0 : -8;
}
int hex_rp2354_settings_init(uint32_t a, uint32_t b) {
  if (!owner(0) || a % 4096 || b % 4096 || a == b ||
      PICO_FLASH_SIZE_BYTES < 4096 || a > PICO_FLASH_SIZE_BYTES - 4096 ||
      b > PICO_FLASH_SIZE_BYTES - 4096 || a < HEX_SETTINGS_IMAGE_END ||
      b < HEX_SETTINGS_IMAGE_END)
    return -2;
  if (state.initialized && (state.offsets[0] != a || state.offsets[1] != b))
    return -3;
  static const HexSettingsOps ops = {owner,      open_store,  close_store,
                                     read_store, erase_store, program};
  HexSettingsConfig c = {1, &ops, &state};
  if (!state.initialized) {
    state.offsets[0] = a;
    state.offsets[1] = b;
  }
  int e = hex_settings_init(&c);
  if (!e)
    state.initialized = 1;
  return e;
}
