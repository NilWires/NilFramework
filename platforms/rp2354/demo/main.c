#include "profile.h"
#include "nilframework_rp2354_async_managed.h"
#include "config.h"
#include "pico/stdlib.h"
#if HEX_DEMO_USB
#include <stdio.h>
#endif

extern int32_t ha_entry(HaContext *, int32_t iteration);
/* Inspect using SWD later. Zero until an application/board is explicitly ready.
 * Volatile gate keeps the complete program linked without driving guessed pins. */
volatile int32_t nilframework_demo_enabled;
volatile int32_t nilframework_demo_result, nilframework_demo_status;
void hex_demo_service(void) { tight_loop_contents(); }
int main(void)
{
#if HEX_DEMO_USB
    stdio_init_all();
    printf("NilFramework DevicesDemo: waiting for explicit board enable\r\n");
#endif
    int32_t iteration = 0;
    while (true)
    {
        if (!nilframework_demo_enabled)
        {
            sleep_ms(100);
            continue;
        }
        int32_t status = hex_demo_runtime_init(0);
        if (!status) status = hex_rp2354_devices_init(&hex_demo_devices_config);
        if (!status) status = hex_rp2354_async_bind(&hex_demo_context);
        if (!status)
        {
            nilframework_demo_result = ha_entry(&hex_demo_context, iteration);
            status = hex_demo_finish();
        }
        /* An abnormal native/managed exit must not reinitialize a live arena. */
        if (!status) status = hex_rp2354_async_unbind();
        if (!status) status = hex_rp2354_devices_deinit();
        nilframework_demo_status = status;
#if HEX_DEMO_USB
        printf("result=%ld status=%ld heap observed=%lu/%u bytes objects=%lu\r\n", (long)nilframework_demo_result,
               (long)status, (unsigned long)hex_demo_profile.max_unavailable_heap, HEX_DEMO_HEAP_BYTES,
               (unsigned long)hex_demo_profile.max_objects);
#endif
        if (status)
        {
            nilframework_demo_enabled = 0;
            while (true) sleep_ms(100);
        }
        if (nilframework_demo_result < 0)
            nilframework_demo_enabled = 0;
        else
            iteration = (iteration + 1) & 0xff;
        sleep_ms(1000);
    }
}
