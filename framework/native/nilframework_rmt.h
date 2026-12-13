#ifndef NILFRAMEWORK_RMT_H
#define NILFRAMEWORK_RMT_H
#include <stdint.h>
#include <stddef.h>
/* Serialized owner only. A provider must arbitrate pins/memory with all SDK
   clients. The copied configuration has 18 int32 words: direction (0 TX/1 RX),
   pin, Hz, blocks, invert, carrier enable, carrier level, carrier Hz,
   IEEE binary32 duty percent, idle level, idle enable, looping, loop count,
   filter ns, idle ns, receive timeout ms, receive symbols, carrier-always-on.
   Raw symbol bytes use little-endian ESP RMT 15+1+15+1 packing.
   Provider operations borrow all buffers only until return. Async TX MUST
   copy before returning; no managed pointer may outlive a call, even on error.
   close must quiesce hardware before success; failures retain ownership.
   change is atomic: any error leaves the old configuration intact.
   RX batches are copied and consumed on successful receive; later managed OOM
   may discard a batch, never retain a native lease. No hidden retries. */
typedef struct {
 int capacity;
 int (*open)(const int32_t *config,uintptr_t *handle);
 int (*close)(uintptr_t handle);
 int (*send)(uintptr_t handle,const uint8_t *data,int bytes,int wait);
 int (*start)(uintptr_t handle,int start);
 int (*receive)(uintptr_t handle,uint8_t *data,int capacity,int timeout_ms,int *bytes);
 int (*idle)(uintptr_t handle);
 int (*change)(uintptr_t handle,const int32_t *config);
} HexRmtOps;
int hex_rmt_init(uint32_t version,const HexRmtOps *ops);
int32_t hex_rmt_open(const int32_t *config,int32_t count);
int32_t hex_rmt_close(int32_t token);
int32_t hex_rmt_change(int32_t token,int32_t field,int32_t value);
int32_t hex_rmt_send(int32_t token,const uint8_t *data,int32_t bytes,int32_t wait);
int32_t hex_rmt_receive(int32_t token,uint8_t *data,int32_t capacity,int32_t timeout_ms);
int32_t hex_rmt_start(int32_t token,int32_t start);
int32_t hex_rmt_idle(int32_t token);
#endif
