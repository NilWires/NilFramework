#ifndef NILFRAMEWORK_I2S_H
#define NILFRAMEWORK_I2S_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional copied serialized-owner I2S service v1, <=2 open buses.
   No peripheral, pins, clock, audio codec or DMA provider is installed by default.
   BSP arbitrates GPIO/SPI/I2S aliases and DMA resources against all SDK clients.
   Configuration is borrowed during open; copy it if needed later.
   Open returns any partial handle on failure and the actual managed-byte frame
   alignment (1..8) on success. Close may fail; ownership is retained for retry.
   transfer is synchronous, finite-time and must report the exact byte count.
   NEVER retain a borrowed buffer, including on timeout/error. DMA must use
   native-owned staging if quiescence cannot otherwise be guaranteed. A failed
   transfer makes the stream close-only; it is never silently retried.
   route: public bus, signal 0=MCK 1=BCK 2=WS 3=DATA_OUT 4=DATA_IN; optional.
   All return 0 on success or negative status; route read returns pin/-1. */
typedef struct {int32_t bus,rate,mode,bits,channels,format,buffer_bytes;} HexI2sSettings;
typedef struct {int capacity;int (*open)(const HexI2sSettings *,uintptr_t *,int *frame_bytes);int (*transfer)(uintptr_t,int read,uint8_t *,int length,int *transferred);int (*close)(uintptr_t);int (*route)(int bus,int signal,int pin,int write);} HexI2sOps;
int hex_i2s_init(uint32_t version,const HexI2sOps *);
int32_t hex_i2s_open(int32_t bus,int32_t rate,int32_t mode,int32_t bits,int32_t channels,int32_t format,int32_t buffer_bytes);
int32_t hex_i2s_transfer(int32_t token,int32_t read,uint8_t *buffer,int32_t capacity,int32_t offset,int32_t length);
int32_t hex_i2s_close(int32_t token);
int32_t hex_i2s_function(int32_t function,int32_t pin,int32_t write);
#ifdef __cplusplus
}
#endif
#endif
