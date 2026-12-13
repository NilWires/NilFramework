#ifndef NILFRAMEWORK_ONEWIRE_H
#define NILFRAMEWORK_ONEWIRE_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional serialized-owner service v1. The BSP owns pin/UART leases and the
   electrical timing of each operation; no managed/GC pointers cross this ABI.
   Negative status is an error; reset/bit return 0..1, byte returns 0..255.
   Open returns any partially acquired handle on error. Failed close retains
   ownership and must be retryable. No automatic hardware/provider selection. */
typedef struct {int (*open)(uintptr_t *);int (*reset)(uintptr_t);int (*bit)(uintptr_t,int);int (*byte)(uintptr_t,int);int (*close)(uintptr_t);} HexOneWireOps;
int hex_onewire_init(uint32_t version,const HexOneWireOps *);
int32_t hex_onewire_open(void);
int32_t hex_onewire_reset(int32_t token);
int32_t hex_onewire_bit(int32_t token,int32_t value);
int32_t hex_onewire_byte(int32_t token,int32_t value);
int32_t hex_onewire_close(int32_t token);
#ifdef __cplusplus
}
#endif
#endif
