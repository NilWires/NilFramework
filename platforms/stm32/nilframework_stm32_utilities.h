#ifndef NILFRAMEWORK_STM32_UTILITIES_H
#define NILFRAMEWORK_STM32_UTILITIES_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
int32_t hex_stm32_unique_id(uint8_t *bytes,int32_t length);
uint32_t hex_stm32_device_id(void);
uint32_t hex_stm32_revision_id(void);
/* Optional backup-register service v1. BSP owns the boot-lifetime READY RTC
   handle, peripheral clock and backup-domain write access. No implicit clock,
   power/reset configuration and no concurrent ISR/BSP register modifications.
   Register count must fit the actual family. Bytes are little endian; writes
   preserve neighboring bytes. This is RTC backup registers, not backup SRAM. */
typedef struct {uint32_t version;void *rtc;int register_count;} HexStm32BackupConfig;
int hex_stm32_backup_init(const HexStm32BackupConfig *);
int32_t hex_stm32_backup_size(void);
int32_t hex_stm32_backup_read(uint32_t position,uint8_t *bytes,int32_t length);
int32_t hex_stm32_backup_write(uint32_t position,const uint8_t *bytes,int32_t length);
#ifdef __cplusplus
}
#endif
#endif
