#include "profile.h"
#include "config.h"
#include "nilframework_rp2354_async_managed.h"
#include "dma_model.h"
#include "pico.h"
extern void device_simulator_reset(void);
extern int device_simulator_finish(void);
extern void pico_test_mask(uint16_t);
HaContext *demo_test_boot(int32_t stress_gc)
{
    if (hex_demo_runtime_init(stress_gc)) return NULL;
    device_simulator_reset();
    pico_test_mask(0xa5);
    if (hex_rp2354_devices_init(&hex_demo_devices_config)) return NULL;
    if (hex_rp2354_async_bind(&hex_demo_context)) return NULL;
    return &hex_demo_context;
}
void hex_demo_service(void) { tight_loop_contents(); }
int32_t demo_test_finish(void)
{
    int32_t status = hex_demo_finish();
    if (!status) status = device_simulator_finish();
    return status;
}
