#ifndef NILFRAMEWORK_OPENTHREAD_H
#define NILFRAMEWORK_OPENTHREAD_H
#include <stdint.h>
#define HEX_OT_MAX_DATAGRAM 512
/* Port callbacks are serialized by the OpenThread lock. Borrowed byte pointers
 * are copied before returning; no managed entry on the producer task. */
typedef void (*HexOtRole)(int role);
typedef void (*HexOtReceive)(const uint8_t address[16],int port,const uint8_t *data,int length);
int hx_ot_start(const uint8_t *,int,int,HexOtRole,HexOtReceive);
int hx_ot_stop(void);
int hx_ot_send(const uint8_t *,int,const uint8_t *,int);
int hx_ot_address(uint8_t *);
int hx_ot_role(void);
int hex_ot_stack_start(void);
int hex_ot_stack_stop(void);
int32_t hex_ot_open(int32_t token,int32_t port,const uint8_t *dataset,int32_t length);
int32_t hex_ot_close(int32_t handle);
int32_t hex_ot_role(int32_t handle);
int32_t hex_ot_send(int32_t handle,const uint8_t *address,int32_t address_length,int32_t port,const uint8_t *data,int32_t length);
int32_t hex_ot_address(int32_t handle,uint8_t *address,int32_t length);
int32_t hex_ot_copy(int32_t handle,int32_t ticket,uint8_t *data,int32_t length,uint8_t *address,int32_t address_length);
int32_t hex_ot_pump(int32_t handle,int32_t budget,int32_t *token,int32_t *processed);
int32_t hex_ot_dropped(int32_t handle);
#endif
