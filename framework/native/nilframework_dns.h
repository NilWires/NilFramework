#ifndef NILFRAMEWORK_DNS_H
#define NILFRAMEWORK_DNS_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
typedef struct {int32_t family;uint32_t scope;uint8_t address[16];} HexResolvedAddress;
/* Serialized synchronous lookup. Provider copies values and frees all resolver
   allocations before returning. No host/output buffer may be retained. */
typedef struct {int (*lookup)(const char *host,HexResolvedAddress *,int capacity);} HexDnsOps;
int hex_dns_init(uint32_t version,const HexDnsOps *);
/* Output record: LE uint32 family, LE uint32 scope, 16 network-order bytes. */
int32_t hex_dns_resolve(const uint8_t *host,int32_t count,uint8_t *output,int32_t capacity);
/* Optional lookup that does not wait, one at a time. begin starts it and returns 0, or -6 when
   the provider cannot start one now; the caller then uses the synchronous lookup. poll waits
   up to wait_ms and returns -10035 while there is no answer yet, afterwards what lookup would
   return. A lookup that is not polled to its end needs no cancelling: begin drops its answer,
   and answers -6 for as long as it is still running. Provider functions other than poll may run
   on another thread of the provider; poll and begin are called from the managed context. */
typedef struct {int (*begin)(const char *host);int (*poll)(HexResolvedAddress *,int capacity,int wait_ms);} HexDnsAsyncOps;
int hex_dns_async_init(uint32_t version,const HexDnsAsyncOps *);
int32_t hex_dns_resolve_begin(const uint8_t *host,int32_t count);
int32_t hex_dns_resolve_poll(uint8_t *output,int32_t capacity,int32_t wait_ms);
int hex_esp32_dns_init(void);
#ifdef __cplusplus
}
#endif
#endif
