#ifndef NILFRAMEWORK_SOCKET_OPTIONS_H
#define NILFRAMEWORK_SOCKET_OPTIONS_H
#include "nilframework_sockets.h"
#ifdef __cplusplus
extern "C" {
#endif
/* Additive boolean-option extension. Existing socket/server/TLS ABIs stay intact.
 * Managed numeric option IDs are mapped by the provider, never passed to an OS.
 * Install only after socket initialization with no live socket leases. */
typedef struct {int (*set_boolean)(uintptr_t,int level,int name,int value);} HexSocketOptionOps;
int hex_socket_options_init(uint32_t version,const HexSocketOptionOps *);
int32_t hex_socket_set_boolean_option(int32_t token,int32_t level,int32_t name,int32_t value);
#ifdef __cplusplus
}
#endif
#endif
