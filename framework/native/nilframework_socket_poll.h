#ifndef NILFRAMEWORK_SOCKET_POLL_H
#define NILFRAMEWORK_SOCKET_POLL_H
#include "nilframework_sockets.h"
#ifdef __cplusplus
extern "C" {
#endif
/* Additive optional extension; install with no live sockets after socket init.
 * poll returns 0/1 or a negative socket error. Timeout is in microseconds,
 * -1 means infinite. Native provider waits do not pump managed callbacks. */
typedef struct {int (*poll)(uintptr_t,int microseconds,int mode);} HexSocketPollOps;
int hex_socket_poll_init(uint32_t version,const HexSocketPollOps *);
int32_t hex_socket_poll(int32_t token,int32_t microseconds,int32_t mode);
#ifdef __cplusplus
}
#endif
#endif
