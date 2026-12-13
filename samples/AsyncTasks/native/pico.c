#include "nilframework_rp2354_devices.h"
/* Compile/link validation configuration, not an Olimex board profile.
 * Tests supply SDK doubles. Change these routes and the expected I2C data
 * before using the example with an actual peripheral. */
int32_t hex_async_sample_init(void) {
    const HexRpDevicesConfig config={
        .allowed_pins=(UINT64_C(1)<<4)|(UINT64_C(1)<<5)|(UINT64_C(1)<<16)|(UINT64_C(1)<<18)|(UINT64_C(1)<<19),
        .spi={{18,19,16},{-1,-1,-1}}, .i2c={{4,5,true},{-1,-1,false}},
        .spi_timeout_us=100000,.i2c_timeout_us=100000
    };
    return hex_rp2354_devices_init(&config);
}
int32_t hex_async_sample_deinit(void){return hex_rp2354_devices_deinit();}
