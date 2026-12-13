#ifndef NILFRAMEWORK_I2C_SLAVE_H
#define NILFRAMEWORK_I2C_SLAVE_H
#include <stdint.h>
/* Additive serialized-owner service, not a runtime ABI change. Native RX
 * staging contains no managed pointer. Normal timeout returns a partial count. */
int32_t hex_i2c_slave_open(int32_t bus,int32_t address);
int32_t hex_i2c_slave_close(int32_t handle);
int32_t hex_i2c_slave_read(int32_t handle,uint8_t *buffer,int32_t offset,int32_t count,int32_t timeout);
int32_t hex_i2c_slave_write(int32_t handle,const uint8_t *buffer,int32_t offset,int32_t count,int32_t timeout);
#endif
