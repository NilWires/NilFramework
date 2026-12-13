/* Reuse the actual Pico SDK double implementations, not a scripted SPI status. */
#include "../pico_devices/adapter_tests.c"
#include "nilframework_stacktrace.h"
alignas(max_align_t) static uint8_t spi_arena[65536];
static HaContext spi_context;
extern int32_t ha_entry(HaContext *);
void abort(void){__builtin_trap();}
int run_spi_exceptions(void){
    if(ha_context_init(&spi_context,spi_arena,sizeof(spi_arena))!=HA_OK)return 1;
    spi_context.stress_gc=1;device_simulator_reset();
    int result=ha_entry(&spi_context);
    if(result!=255 || spi_context.pending_exception)return result+1000;
    if(hex_rp2354_devices_deinit()!=0 || pico_dma_claimed() || fault)return 2;
    if(ha_collect(&spi_context)!=HA_OK || spi_context.handles || spi_context.roots || spi_context.value_roots)return 3;
    spi_context.statics=NULL;HaHeapStats stats;
    if(ha_collect(&spi_context)!=HA_OK || ha_heap_stats(&spi_context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 4;
    return 0;
}
