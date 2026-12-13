#include "nilframework_runtime.h"
#include "nilframework_callbacks.h"
#include "nilframework_openthread.h"
#include "nilframework_port.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include <stdalign.h>
static alignas(max_align_t) uint8_t arena[65536];
static HaContext context;
HaCallbackRegistry hex_callback_registry;
volatile int hex_ot_demo_enable,hex_ot_demo_run=1,hex_ot_demo_status,hex_ot_demo_result;
static TaskHandle_t managed_owner;
static int allowed(HaContext *c,void *state){(void)c;(void)state;return !xPortInIsrContext() && xTaskGetCurrentTaskHandle()==managed_owner;}
extern int ha_entry(HaContext *);
void hex_ot_demo_warmup(void){vTaskDelay(pdMS_TO_TICKS(180));}
int hex_ot_demo_service(void){vTaskDelay(pdMS_TO_TICKS(10));return hex_ot_demo_run;}
void app_main(void) {
    // Build-only demo: no GPIO, radio or managed application starts before enable.
    while(!hex_ot_demo_enable)vTaskDelay(pdMS_TO_TICKS(100));
    HxPortConfig config={.pin_count=31,.allowed={0x4c0},.timeout_ms=100};
    config.spi[0]=config.spi[1]=(HxSpiBus){.sck=-1,.mosi=-1,.miso=-1};
    config.i2c[0]=(HxI2cBus){.sda=6,.scl=7,.speed=1};config.i2c[1]=(HxI2cBus){.sda=-1,.scl=-1};
    if(hex_port_init(&config)){hex_ot_demo_status=1;return;}
    if(hex_ot_stack_start()){hex_port_deinit();hex_ot_demo_status=1;return;}
    managed_owner=xTaskGetCurrentTaskHandle();
    if(ha_context_init(&context,arena,sizeof(arena)) || ha_callbacks_bind(&context,&hex_callback_registry,allowed,NULL)){hex_port_deinit();hex_ot_stack_stop();hex_ot_demo_status=2;return;}
    hex_ot_demo_result=ha_entry(&context);
    if(context.pending_exception)hex_ot_demo_status=100+ha_exception_kind(&context);
    if(context.roots || context.value_roots || context.handles || context.eh_frames){hex_ot_demo_status=3;return;}
    if(ha_callbacks_unbind(&context,&hex_callback_registry) || hex_port_deinit() || hex_ot_stack_stop())hex_ot_demo_status=4;
}
