/* Dedicated native test firmware: I2C0 GP4/GP5, address 0x48, no LED assumption. */
#include "pico/stdlib.h"
#include "pico/i2c_slave.h"
#include "peer_memory.h"
#include <stdio.h>

static PeerMemory memory;
static void event(i2c_inst_t *bus,i2c_slave_event_t kind)
{
    switch (kind) {
    case I2C_SLAVE_RECEIVE:peer_receive(&memory,i2c_read_byte_raw(bus));break;
    case I2C_SLAVE_REQUEST:i2c_write_byte_raw(bus,peer_request(&memory));break;
    case I2C_SLAVE_FINISH:peer_finish(&memory);break;
    }
}
int main(void)
{
    stdio_init_all();
    peer_reset(&memory);
    gpio_set_function(4,GPIO_FUNC_I2C);gpio_set_function(5,GPIO_FUNC_I2C);
    gpio_pull_up(4);gpio_pull_up(5);
    i2c_init(i2c0,100000);
    i2c_slave_init(i2c0,0x48,event);
    printf("NilFramework I2C test peer: GP4 SDA, GP5 SCL, address 0x48\n");
    for (;;) sleep_ms(1000);
}
