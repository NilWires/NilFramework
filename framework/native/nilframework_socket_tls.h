#ifndef NILFRAMEWORK_SOCKET_TLS_H
#define NILFRAMEWORK_SOCKET_TLS_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Separate extension, leaving HexSocketOps unchanged. Serialized owner only.
   A connected TCP token is exclusively leased while a TLS engine owns it.
   Plain operations and close are rejected until the lease is released AFTER
   TLS engine quiescence. Lease generations reject stale use after release.
   TLS transports borrow bytes only for the call. Positive timeouts are finite
   milliseconds; zero/infinite is deliberately disallowed on this path. */
int32_t hex_socket_tls_acquire(int32_t socket_token);
int32_t hex_socket_tls_release(int32_t lease);
int32_t hex_socket_tls_send(int32_t lease,const uint8_t *data,int32_t count,int32_t timeout_ms);
int32_t hex_socket_tls_receive(int32_t lease,uint8_t *data,int32_t count,int32_t timeout_ms);
int32_t hex_socket_tls_available(int32_t lease);
/* By the socket token, for the owner of a leased socket: 1 when encrypted input
   or the end of the stream can be read without waiting, 0 after the wait of
   the given microseconds, a negative error, or -6 without the poll extension.
   It consumes nothing, so the engine's view of the transport is unchanged. */
int32_t hex_socket_tls_readable(int32_t socket_token,int32_t microseconds);
#ifdef __cplusplus
}
#endif
#endif
