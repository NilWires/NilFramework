#ifndef NILFRAMEWORK_SOCKET_CONNECT_H
#define NILFRAMEWORK_SOCKET_CONNECT_H
#include "nilframework_sockets.h"
#ifdef __cplusplus
extern "C" {
#endif
/* Additive optional extension; install with no live sockets after socket init.
 * begin starts a connect without waiting for the peer and finish reads its
 * outcome: both return 0 when connected, 1 while the attempt is in progress,
 * or a negative socket error. A finished attempt, failed or not, must make the
 * socket writable for the poll extension, which a provider of this extension
 * must install as well. Without this extension a connect
 * waits inside the provider and managed callbacks do not run meanwhile. */
typedef struct {
 int (*begin)(uintptr_t,const uint8_t *,int family,uint32_t scope,int port);
 int (*finish)(uintptr_t);
} HexSocketConnectOps;
int hex_socket_connect_init(uint32_t version,const HexSocketConnectOps *);
int32_t hex_socket_connect_begin(int32_t token,const uint8_t *,int32_t family,uint32_t scope,int32_t port);
int32_t hex_socket_connect_finish(int32_t token);
#ifdef __cplusplus
}
#endif
#endif
