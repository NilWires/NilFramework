#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include "nilframework_platform.h"
#include "nilframework_settings.h"
#include "nvs.h"
#include "nvs_flash.h"
#include <stddef.h>
#if !defined(NILFRAMEWORK_ESP32)
#error Wrong settings backend
#endif
typedef struct {
  TaskHandle_t owner;
  nvs_handle_t handle;
  int initialized, opened, cached, working;
  char partition[16], name[16];
  uint8_t bytes[4096];
} State;
static State state;
static const char *bank_key(int bank) {
  return bank ? "settings1" : "settings0";
}
static int owner(void *s) {
  State *p = s;
  return !xPortInIsrContext() && xTaskGetCurrentTaskHandle() == p->owner;
}
static int open_store(void *s) {
  State *p = s;
  if (nvs_flash_init_partition(p->partition) != ESP_OK)
    return -8; /* Never erase or repair a partition implicitly. */
  if (nvs_open_from_partition(p->partition, p->name, NVS_READWRITE,
                              &p->handle) != ESP_OK)
    return -8;
  p->opened = 1;
  p->cached = -1;
  p->working = 0;
  return 0;
}
static void close_store(void *s) {
  State *p = s;
  if (p->opened)
    nvs_close(p->handle);
  p->opened = p->working = 0;
  p->cached = -1;
}
static int range(int b, int at, int n) {
  return b >= 0 && b < 2 && at >= 0 && n >= 0 && at <= 4096 - n;
}
static int read_store(void *s, int bank, int at, uint8_t *out, int n) {
  State *p = s;
  if (!p->opened || !range(bank, at, n) || (!out && n))
    return -2;
  if (p->cached != bank) {
    size_t size = sizeof(p->bytes);
    esp_err_t e = nvs_get_blob(p->handle, bank_key(bank), p->bytes, &size);
    if (e == ESP_ERR_NVS_NOT_FOUND) {
      for (int i = 0; i < 4096; i++)
        p->bytes[i] = 255;
    } else if (e != ESP_OK || size != sizeof(p->bytes))
      return -8;
    p->cached = bank;
  }
  for (int i = 0; i < n; i++)
    out[i] = p->bytes[at + i];
  return 0;
}
static int erase_store(void *s, int bank) {
  State *p = s;
  if (!p->opened || bank < 0 || bank > 1)
    return -2; /* Stage a whole-bank NVS blob; only final header programming
                  commits it. */
  for (int i = 0; i < 4096; i++)
    p->bytes[i] = 255;
  p->cached = bank;
  p->working = 1;
  return 0;
}
static int program(void *s, int bank, int at, const uint8_t *in, int n) {
  State *p = s;
  if (!p->opened || !p->working || p->cached != bank || !range(bank, at, n) ||
      at % 256 || n != 256 || !in)
    return -2;
  for (int i = 0; i < n; i++) {
    if ((p->bytes[at + i] & in[i]) != in[i])
      return -8;
    p->bytes[at + i] = in[i];
  }
  if (at)
    return 0;
  esp_err_t e =
      nvs_set_blob(p->handle, bank_key(bank), p->bytes, sizeof(p->bytes));
  if (e == ESP_OK)
    e = nvs_commit(p->handle);
  p->working = 0;
  p->cached = -1;
  if (e != ESP_OK) { /* Drop SDK pending state before recovery reads, including
                        ambiguous commit failure. */
    nvs_close(p->handle);
    p->opened = 0;
    if (nvs_open_from_partition(p->partition, p->name, NVS_READWRITE,
                                &p->handle) == ESP_OK)
      p->opened = 1;
    return -8;
  }
  return 0;
}
static int name_len(const char *p) {
  if (!p)
    return -1;
  for (int i = 0; i < 16; i++) {
    if (!p[i])
      return i;
    if (!((p[i] >= 'a' && p[i] <= 'z') || (p[i] >= 'A' && p[i] <= 'Z') ||
          (p[i] >= '0' && p[i] <= '9') || p[i] == '_'))
      return -1;
  }
  return -1;
}
static int equal(const char *a, const char *b) {
  for (int i = 0; i < 16; i++) {
    if (a[i] != b[i])
      return 0;
    if (!a[i])
      return 1;
  }
  return 0;
}
int hex_esp32_settings_init(const char *partition, const char *name) {
  int a = name_len(partition), b = name_len(name);
  if (a < 1 || b < 1 || xPortInIsrContext())
    return -2;
  if (state.initialized &&
      (!equal(state.partition, partition) || !equal(state.name, name)))
    return -3;
  if (!state.initialized) {
    state.owner = xTaskGetCurrentTaskHandle();
    for (int i = 0; i <= a; i++)
      state.partition[i] = partition[i];
    for (int i = 0; i <= b; i++)
      state.name[i] = name[i];
  }
  static const HexSettingsOps ops = {owner,      open_store,  close_store,
                                     read_store, erase_store, program};
  HexSettingsConfig c = {1, &ops, &state};
  int e = hex_settings_init(&c);
  if (!e)
    state.initialized = 1;
  return e;
}
