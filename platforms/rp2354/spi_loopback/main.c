#include "nilframework_runtime.h"
#include "board_config.h"
#include "pico/stdlib.h"
#include <stdalign.h>
#include <stdio.h>

alignas(max_align_t) static unsigned char hex_smoke_arena[HEX_DEMO_HEAP_BYTES];
static HaContext context;
extern int32_t ha_entry(HaContext *, int32_t);

int main(void)
{
    stdio_init_all();
    int status=ha_context_init(&context,hex_smoke_arena,sizeof(hex_smoke_arena));
    const HexRpSpiPins *spi=&hex_board_devices_config.spi[0];
    if(!status && (spi->sck!=6 || spi->tx!=7 || spi->rx!=4)) status=HEX_RP_ARGUMENT;
    if(!status) status=hex_rp2354_devices_init(&hex_board_devices_config);
    if(status) {
        while(true) { printf("NilFramework SpiLoopback init=%d ERROR\n",status); sleep_ms(1000); }
    }
    uint32_t iteration=0;
    while(true) {
        int32_t result=ha_entry(&context,(int32_t)(iteration&INT32_MAX));
        int exception=ha_exception_kind(&context);
        int roots_ok=!context.roots && !context.value_roots && !context.eh_frames && !context.handles;
        int gc=ha_collect(&context);
        int healthy=!exception && roots_ok && gc==HA_OK && result>=0 && result<=256;
        printf("NilFramework SpiLoopback board=%s iteration=%lu bus=0 hz=1000000 bytes=256 mismatches=%ld exception=%d gc=%d %s\n",
            HEX_BOARD_ID,(unsigned long)iteration,(long)result,exception,gc,
            !healthy ? "ERROR" : result ? "WAIT_LOOPBACK" : "PASS");
        /* A missing jumper is recoverable; each call disposes its SPI device.
           Unexpected managed/native failure requires a reset, not arena reuse. */
        if(!healthy) while(true) { sleep_ms(1000); printf("NilFramework SpiLoopback halted ERROR\n"); }
        iteration++;
        sleep_ms(500);
    }
}
