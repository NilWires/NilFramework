#ifndef NILFRAMEWORK_SETTINGS_H
#define NILFRAMEWORK_SETTINGS_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Two exclusively owned 4096-byte banks; 256-byte program units. A provider may
   erase a larger physical sector, but that entire sector must be reserved.
   Open/close acquire/release resources. No automatic formatting of corrupt
   data. */
typedef struct {
  int (*owner)(void *);
  int (*open)(void *);
  void (*close)(void *);
  int (*read)(void *, int bank, int offset, uint8_t *, int count);
  int (*erase)(void *, int bank);
  int (*program)(void *, int bank, int offset, const uint8_t *, int count);
} HexSettingsOps;
typedef struct {
  uint32_t version;
  const HexSettingsOps *ops;
  void *state;
} HexSettingsConfig;
int hex_settings_init(const HexSettingsConfig *);
int32_t hex_settings_open(void);
int32_t hex_settings_close(int32_t token);
int32_t hex_settings_length(int32_t token, const uint8_t *key, int32_t key_len);
int32_t hex_settings_read(int32_t token, const uint8_t *key, int32_t key_len,
                          uint8_t *value, int32_t capacity);
int32_t hex_settings_write(int32_t token, const uint8_t *key, int32_t key_len,
                           const uint8_t *value, int32_t length);
int32_t hex_settings_delete(int32_t token, const uint8_t *key, int32_t key_len);
int hex_rp2354_settings_init(uint32_t first_offset, uint32_t second_offset);
int hex_esp32_settings_init(const char *partition, const char *name_space);
int hex_stm32_settings_init(uint32_t first_address, uint32_t first_sector,
                            uint32_t second_address, uint32_t second_sector,
                            uint32_t voltage_range, uint32_t linked_image_end);
#ifdef __cplusplus
}
#endif
#endif
