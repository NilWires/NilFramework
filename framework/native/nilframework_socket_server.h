#ifndef NILFRAMEWORK_SOCKET_SERVER_H
#define NILFRAMEWORK_SOCKET_SERVER_H
#include "nilframework_sockets.h"
#ifdef __cplusplus
extern "C" {
#endif
/* Separate optional extension: the client provider ABI remains unchanged.
   Install only with no open sockets, after hex_sockets_init. accept transfers
   a newly owned descriptor on success; failure must not acquire a resource. */
typedef struct {int (*listen)(uintptr_t,int backlog);int (*accept)(uintptr_t,int timeout,uintptr_t *);} HexSocketServerOps;
int hex_socket_server_init(uint32_t version,const HexSocketServerOps *);
int32_t hex_socket_listen(int32_t token,int32_t backlog);
int32_t hex_socket_accept(int32_t token,int32_t timeout);
#ifdef __cplusplus
}
#endif
#endif
