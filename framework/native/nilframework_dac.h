#ifndef NILFRAMEWORK_DAC_H
#define NILFRAMEWORK_DAC_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
enum {HEX_DAC_ARGUMENT=-2,HEX_DAC_BUSY=-3,HEX_DAC_HANDLE=-4,HEX_DAC_UNSUPPORTED=-6,HEX_DAC_TIMEOUT=-7,HEX_DAC_IO=-8,HEX_DAC_LIMIT=-9,HEX_DAC_CLEANUP=-11};
typedef struct {int controller_id,channels,bits;} HexDacInfo;
/* Serialized owner, copied capabilities (<=4 controllers, <=16 channels each).
   Eight simultaneous native leases. Successful open returns nonzero handle.
   Failed open must return any partially acquired handle for core cleanup.
   Failed close retains ownership; retries must be safe. No managed pointers. */
typedef struct {int (*count)(void);int (*info)(int ordinal,HexDacInfo *);int (*open)(int ordinal,int channel,uintptr_t *handle);int (*write)(uintptr_t,int value);int (*close)(uintptr_t);} HexDacOps;
int hex_dac_init(uint32_t version,const HexDacOps *);
int32_t hex_dac_count(void);
int32_t hex_dac_info(int32_t ordinal,int32_t field);
int32_t hex_dac_open(int32_t ordinal,int32_t channel);
int32_t hex_dac_write(int32_t token,int32_t value);
int32_t hex_dac_close(int32_t token);
int hex_dac_recover(void);
#ifdef __cplusplus
}
#endif
#endif
