#ifndef NILFRAMEWORK_TLS_H
#define NILFRAMEWORK_TLS_H
#include <stddef.h>
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional synchronous TLS engine, copied table, serialized owner. All input
   buffers are borrowed ONLY during open/read/write. open must parse or copy
   any persistent material before return. Handshake, trust-chain/signature,
   time and hostname verification belong to the engine, never to the decoder.
   No application plaintext may be sent before authenticated open succeeds.
   Successful write counts are flushed to encrypted transport before return;
   there is no independent deferred-flush operation in this compact contract.
   Transport is exclusively owned through nilframework_socket_tls.h. close must
   quiesce the engine and erase owned secret material before success; failure
   retains its handle and transport lease for retry. No native thread may call
   managed code. Errors must never cause a plaintext fallback. */
typedef struct {
 int server,protocol,verification,timeout_ms;
 const uint8_t *host,*certificate,*private_key,*anchor;
 int host_length,certificate_length,private_key_length,anchor_length;
 /* Set only for an engine that has the handshake operation: open prepares the
    engine and returns without waiting for the peer. */
 int deferred;
} HexTlsConfig;
typedef struct {
 int capacity;
 int (*open)(const HexTlsConfig *config,int transport_lease,uintptr_t *handle);
 int (*close)(uintptr_t handle);
 int (*read)(uintptr_t handle,uint8_t *data,int capacity,int timeout_ms,int *count);
 int (*write)(uintptr_t handle,const uint8_t *data,int length,int timeout_ms,int *count);
 int (*available)(uintptr_t handle);
 /* Optional, read only from a version 2 table. One step of a deferred
    handshake: 0 when it is complete, 1 when it needs input that has not
    arrived, 2 after one record of input was taken and more work remains, a
    negative error. With wait_ms of 0 it never waits for input; otherwise the
    read for input waits at most that long. The deadline of open still
    applies. */
 int (*handshake)(uintptr_t handle,int wait_ms);
} HexTlsOps;
int hex_tls_init(uint32_t version,const HexTlsOps *ops);
int32_t hex_tls_open(int32_t socket,int32_t server,int32_t protocol,int32_t verification,const uint8_t *host,int32_t host_length,const uint8_t *certificate,int32_t certificate_length,const uint8_t *key,int32_t key_length,const uint8_t *anchor,int32_t anchor_length,int32_t timeout_ms);
/* The same as hex_tls_open, but with an engine that can, the handshake is left
   to hex_tls_handshake: until that returns 0 the token only handshakes or
   closes. A failed step closes the token, like a failed open. */
int32_t hex_tls_open_begin(int32_t socket,int32_t server,int32_t protocol,int32_t verification,const uint8_t *host,int32_t host_length,const uint8_t *certificate,int32_t certificate_length,const uint8_t *key,int32_t key_length,const uint8_t *anchor,int32_t anchor_length,int32_t timeout_ms);
int32_t hex_tls_handshake(int32_t token,int32_t wait_ms);
int32_t hex_tls_close(int32_t token);
int32_t hex_tls_read(int32_t token,uint8_t *data,int32_t capacity,int32_t offset,int32_t count,int32_t timeout_ms);
int32_t hex_tls_write(int32_t token,const uint8_t *data,int32_t capacity,int32_t offset,int32_t count,int32_t timeout_ms);
int32_t hex_tls_available(int32_t token);
int32_t hex_tls_recover_socket(int32_t socket_token);
int hex_tls_bearssl_init(void);
#ifdef __cplusplus
}
#endif
#endif
