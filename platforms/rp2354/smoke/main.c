#include "nilframework_runtime.h"
#include "probe.h"
#include "pico/stdlib.h"
#include <stdio.h>
#ifdef HA_USB_DEBUG
#include "usb_debug.h"
#endif
/* No application GPIO/SPI/I2C setup. USB uses the dedicated USB controller. */
#ifndef HEX_SMOKE_BOARD_ID
#define HEX_SMOKE_BOARD_ID "generic-rp2354"
#endif
int main(void)
{
    stdio_init_all();
#ifdef HA_USB_DEBUG
    ha_usb_debug_init();
#endif
    while(true) {
        int passed=nilframework_smoke_step();
        const HexSmokeReport *r=&nilframework_smoke_report;
        printf("NilFramework board=%s ABI=%u iteration=%lu checks=%ld/255 exception=%ld stress=%lu "
            "gc=%s collections=%lu allocations=%lu reclaimed=%lu live=%lu %s\r\n",
            HEX_SMOKE_BOARD_ID,HA_RUNTIME_ABI,(unsigned long)r->iteration,(long)r->checks,
            (long)r->exception,(unsigned long)r->stress,r->gc_ok ? "PASS" : "FAIL",
            (unsigned long)r->collections,(unsigned long)r->allocations,
            (unsigned long)r->reclaimed,(unsigned long)r->live_objects,passed ? "PASS" : "FAIL");
        sleep_ms(1000);
    }
}
