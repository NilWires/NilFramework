#ifndef NILFRAMEWORK_SOCKET_MULTICAST_H
#define NILFRAMEWORK_SOCKET_MULTICAST_H
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
/* Separate optional extension. Existing client/server vtables are unchanged.
   Serialized owner; membership resources belong to the socket descriptor. */
typedef struct {int (*change)(uintptr_t handle,int join,const uint8_t *group,int family,uint32_t interface_index);} HexSocketMulticastOps;
int hex_socket_multicast_init(uint32_t version,const HexSocketMulticastOps *);
int32_t hex_socket_multicast(int32_t token,int32_t join,const uint8_t *group,int32_t family,uint32_t interface_index);
#ifdef __cplusplus
}
#endif
#endif
