#ifndef MOCK_I2C_H
#define MOCK_I2C_H
#include "pico/platform.h"
#include "pico/time.h"
typedef struct i2c_inst
{
    int bus;
    bool restart_on_next;
} i2c_inst_t;
extern i2c_inst_t mock_i2c[2];
#define i2c0 (&mock_i2c[0])
#define i2c1 (&mock_i2c[1])
uint i2c_init(i2c_inst_t *, uint);
void i2c_deinit(i2c_inst_t *);
uint i2c_set_baudrate(i2c_inst_t *, uint);
uint i2c_get_dreq(i2c_inst_t *, bool);
int i2c_write_blocking_until(i2c_inst_t *, uint8_t, const uint8_t *, size_t, bool, absolute_time_t);
int i2c_read_blocking_until(i2c_inst_t *, uint8_t, uint8_t *, size_t, bool, absolute_time_t);
#endif
