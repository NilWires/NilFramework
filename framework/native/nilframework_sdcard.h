#ifndef NILFRAMEWORK_SDCARD_H
#define NILFRAMEWORK_SDCARD_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional serialized-owner SD service v1. No provider is installed implicitly.
   Slot 0..2 identifies a BSP route, not an invented pin assignment.
   interface: 0=board default, 1=MMC, 2=SPI. width is actual 1/4, bus is the
   public nanoFramework bus number. Unused fields must be zero.
   BSP must arbitrate pins/buses against GPIO/SPI/other SDK clients.
   Failed mount/unmount MUST leave the previous logical mount state intact.
   Unmount refuses live files/cursors. No implicit format or forced media removal.
   Open returns any partial handle on failure; close may fail and is retried.
   After a failed close only state/close are permitted; no mount can reuse a
   partially released provider handle. Successful close consumes the handle. Mount notifications are the BSP's job
   after the volume is usable; queue overflow must not roll back a real mount. */
typedef struct {int32_t slot,interface,width,bus,chip_select;} HexSdCardConfig;
typedef struct {int capacity;int (*open)(const HexSdCardConfig *,uintptr_t *);int (*mount)(uintptr_t);int (*unmount)(uintptr_t);int (*close)(uintptr_t);} HexSdCardOps;
int hex_sdcard_init(uint32_t version,const HexSdCardOps *);
int32_t hex_sdcard_open(int32_t slot,int32_t interface,int32_t width,int32_t bus,int32_t chip_select);
int32_t hex_sdcard_mount(int32_t token);
int32_t hex_sdcard_unmount(int32_t token);
int32_t hex_sdcard_state(int32_t token);
int32_t hex_sdcard_close(int32_t token);
#ifdef __cplusplus
}
#endif
#endif
