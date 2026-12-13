#include "nilframework_runtime.h"
#include "nilframework_rp2354_devices.h"
#include <stdalign.h>
alignas(max_align_t) static unsigned char arena[16384];
static HaContext context;
extern int32_t ha_entry(HaContext *);
volatile int32_t mixed_model_result;
volatile int32_t mixed_adapter_result;
static void adapter_probe(void) {
    uint8_t tx[3]={7,5,12},rx[3]={0};
    int32_t transferred=0;
    int32_t result=hex_gpio_open(25,3);
    result|=hex_gpio_write(25,1);
    result|=hex_gpio_read(25)==1 ? 0 : 1;
    result|=hex_gpio_close(25);
    int32_t spi=hex_spi_open(0,-1,1000000,0,0,8,0,0);
    result|=hex_spi_transfer(spi,tx,0,3,rx,0,3,2,8);
    result|=rx[0]==7 && rx[1]==5 && rx[2]==12 ? 0 : 1;
    result|=hex_spi_close(spi);
    int32_t i2c=hex_i2c_open(0,0x48,0);
    result|=hex_i2c_transfer(i2c,tx,0,3,NULL,0,0,0,&transferred)==1 ? 0 : 1;
    result|=transferred==3 ? 0 : 1;
    result|=hex_i2c_close(i2c);
    mixed_adapter_result=result;
}
int32_t debug_start(void)
{
    const HexRpDevicesConfig config={.allowed_pins=0xffffffffffffULL,
        .spi={{6,7,4},{-1,-1,-1}},.i2c={{0,1,0},{-1,-1,0}},
        .spi_timeout_us=1000,.i2c_timeout_us=1000};
    if(hex_rp2354_devices_init(&config))return -1;
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return -2;
    for(;;) { mixed_model_result=ha_entry(&context);adapter_probe(); }
}
void abort(void) { __builtin_trap(); }
int __aeabi_idiv0(int x) { (void)x; __builtin_trap(); }
int64_t __aeabi_ldiv0(int64_t x) { (void)x; __builtin_trap(); }
