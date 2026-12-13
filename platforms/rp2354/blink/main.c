#include "nilframework_runtime.h"
#include "board_config.h"
#include "hardware/gpio.h"
#include "pico/stdlib.h"
#include <stdalign.h>
#include <stdio.h>

_Static_assert(HEX_BOARD_PIN_Led == 25, "GpioBlink C# sample requires Olimex LED on GPIO25");
alignas(max_align_t) static unsigned char hex_smoke_arena[HEX_DEMO_HEAP_BYTES];
static HaContext context;
extern int32_t ha_entry(HaContext *, int32_t);

int main(void)
{
    stdio_init_all();
    int status=ha_context_init(&context,hex_smoke_arena,sizeof(hex_smoke_arena));
    if(!status) status=hex_rp2354_devices_init(&hex_board_devices_config);
    if(status) {
        while(true) { printf("NilFramework GpioBlink init=%d FAIL\n",status); sleep_ms(1000); }
    }
    uint32_t iteration=0;
    while(true) {
        int32_t result=ha_entry(&context,(int32_t)(iteration&INT32_MAX));
        int exception=ha_exception_kind(&context);
        int expected=(iteration&1u)==0;
        int actual=gpio_get(HEX_BOARD_PIN_Led);
        int output=gpio_is_dir_out(HEX_BOARD_PIN_Led);
        int sio=gpio_get_function(HEX_BOARD_PIN_Led)==GPIO_FUNC_SIO;
        int roots_ok=!context.roots && !context.value_roots && !context.eh_frames && !context.handles;
        int gc=ha_collect(&context);
        int passed=result==expected && actual==expected && output && sio && roots_ok && !exception && gc==HA_OK;
        printf("NilFramework GpioBlink board=%s iteration=%lu pin=25 led=%s read=%d output=%d sio=%d exception=%d gc=%d %s\n",
            HEX_BOARD_ID,(unsigned long)iteration,expected ? "ON" : "OFF",actual,output,sio,exception,gc,passed ? "PASS" : "FAIL");
        if(!passed) {
            (void)hex_gpio_write(HEX_BOARD_PIN_Led,0);
            while(true) { sleep_ms(1000); printf("NilFramework GpioBlink halted FAIL\n"); }
        }
        iteration++;
    }
}
