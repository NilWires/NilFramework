#include "nilframework_runtime.h"
#include "nilframework_rp2354_devices.h"
#include "board_config.h"
#include "pico/stdlib.h"
#include "usb_debug.h"
#include <stdalign.h>
#include <stdio.h>
alignas(max_align_t) unsigned char hex_mixed_arena[HEX_DEMO_HEAP_BYTES];
static HaContext context;
extern int32_t ha_entry(HaContext *);
int main(void)
{
    stdio_init_all();
    ha_usb_debug_init();
    /* The example queries adapter capabilities; no application pins change. */
    if(hex_rp2354_devices_init(&hex_board_devices_config))return 1;
    if(ha_context_init(&context,hex_mixed_arena,sizeof(hex_mixed_arena))!=HA_OK)return 2;
    while(true) {
        int32_t checks=ha_entry(&context);
        printf("NilFramework mixed C#/C checks=%ld/255 %s\r\n",(long)checks,
               checks==255 && !context.pending_exception ? "PASS" : "FAIL");
        sleep_ms(1000);
    }
}
