#ifndef NILFRAMEWORK_SOCKETS_H
#define NILFRAMEWORK_SOCKETS_H
#include <stdint.h>
#include <stddef.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Optional serialized socket service. Negative Winsock-compatible error codes;
   -6 means provider absent. Family 2/23, port in host order, address bytes in
   network order (4/16). No provider may retain borrowed managed buffers.
   close consumes the descriptor on success; failure must retain it for retry.
   The service quarantines failed closes and retries before another open.
   Timeout 0 means infinite, positive values are milliseconds. */
typedef struct {
 int (*open)(int family,int type,int protocol,uintptr_t *);
 int (*close)(uintptr_t);
 int (*bind)(uintptr_t,const uint8_t *,int family,uint32_t scope,int port);
 int (*connect)(uintptr_t,const uint8_t *,int family,uint32_t scope,int port);
 int (*send)(uintptr_t,const uint8_t *,int count,int flags,int timeout);
 int (*receive)(uintptr_t,uint8_t *,int count,int flags,int timeout);
 int (*send_to)(uintptr_t,const uint8_t *,int count,int flags,const uint8_t *address,int family,uint32_t scope,int port,int timeout);
 int (*receive_from)(uintptr_t,uint8_t *,int count,int flags,uint8_t *address,int *family,uint32_t *scope,int *port,int timeout);
 int (*endpoint)(uintptr_t,int remote,uint8_t *address,int *family,uint32_t *scope,int *port);
 int (*available)(uintptr_t);
 int (*shutdown)(uintptr_t,int how);
} HexSocketOps;
int hex_sockets_init(uint32_t version,const HexSocketOps *);
int32_t hex_socket_open(int32_t family,int32_t type,int32_t protocol);
int32_t hex_socket_close(int32_t token);
int32_t hex_socket_bind(int32_t,const uint8_t *,int32_t family,uint32_t scope,int32_t port);
int32_t hex_socket_connect(int32_t,const uint8_t *,int32_t family,uint32_t scope,int32_t port);
int32_t hex_socket_send(int32_t,const uint8_t *,int32_t offset,int32_t count,int32_t flags,int32_t timeout);
int32_t hex_socket_receive(int32_t,uint8_t *,int32_t offset,int32_t count,int32_t flags,int32_t timeout);
int32_t hex_socket_send_to(int32_t,const uint8_t *,int32_t offset,int32_t count,int32_t flags,const uint8_t *address,int32_t family,uint32_t scope,int32_t port,int32_t timeout);
int32_t hex_socket_receive_from(int32_t,uint8_t *,int32_t offset,int32_t count,int32_t flags,uint8_t *address,int32_t *family,uint32_t *scope,int32_t *port,int32_t timeout);
int32_t hex_socket_endpoint(int32_t,int32_t remote,uint8_t *address,int32_t *family,uint32_t *scope,int32_t *port);
int32_t hex_socket_available(int32_t);
int32_t hex_socket_shutdown(int32_t,int32_t how);
int hex_esp32_sockets_init(void);
#ifdef __cplusplus
}
#endif
#endif
