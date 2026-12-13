#ifndef NILFRAMEWORK_MODEL_I2C_SLAVE_H
#define NILFRAMEWORK_MODEL_I2C_SLAVE_H
#include "sdk_model.h"
#include <stdbool.h>
#ifndef CONFIG_I2C_ENABLE_SLAVE_DRIVER_VERSION_2
#define CONFIG_I2C_ENABLE_SLAVE_DRIVER_VERSION_2 1
#endif
typedef void *i2c_slave_dev_handle_t;
typedef struct {int i2c_port,sda_io_num,scl_io_num,clk_source;uint32_t send_buf_depth,receive_buf_depth;uint16_t slave_addr;int addr_bit_len,intr_priority;struct {unsigned allow_pd:1,enable_internal_pullup:1;} flags;} i2c_slave_config_t;
typedef struct {uint8_t *buffer;uint32_t length;} i2c_slave_rx_done_event_data_t;
typedef struct {bool(*on_request)(void*,const void*,void*);bool(*on_receive)(void*,const i2c_slave_rx_done_event_data_t*,void*);} i2c_slave_event_callbacks_t;
int i2c_new_slave_device(const i2c_slave_config_t*,i2c_slave_dev_handle_t*);
int i2c_slave_register_event_callbacks(i2c_slave_dev_handle_t,const i2c_slave_event_callbacks_t*,void*);
int i2c_del_slave_device(i2c_slave_dev_handle_t);
int i2c_slave_write(i2c_slave_dev_handle_t,const uint8_t*,uint32_t,uint32_t*,int);
#endif
