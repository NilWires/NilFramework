#include "nilframework_rp2354_async_managed.h"
#include "board_config.h"
#include "hardware/dma.h"
#include "hardware/spi.h"
#include "pico/stdlib.h"
#include <stdalign.h>
#include <stdio.h>

alignas(max_align_t) static unsigned char hex_smoke_arena[HEX_DEMO_HEAP_BYTES];
static HaContext context;
static unsigned seen_tx,seen_rx,max_handles,pending_calls,pending_gc,probe_errors,transferred;
extern int32_t ha_entry(HaContext *,int32_t);

static uint32_t claimed_channels(void)
{
    uint32_t mask=0;
    for(uint c=0;c<NUM_DMA_CHANNELS;c++) if(dma_channel_is_claimed(c)) mask|=1u<<c;
    return mask;
}

/* Called by C# after Begin and from the Pending loop; never starts DMA itself. */
void hex_dma_loopback_probe(int32_t phase,int32_t value)
{
    if(phase==2) { transferred=(unsigned)value; return; }
    if(phase==1) pending_calls++;
    unsigned handles=0;
    for(HaHandle *h=context.handles;h;h=h->next) handles++;
    if(handles>max_handles) max_handles=handles;
    if(handles!=2) probe_errors++;
    uintptr_t fifo=(uintptr_t)&spi_get_hw(spi0)->dr;
    for(uint c=0;c<NUM_DMA_CHANNELS;c++) {
        if(!dma_channel_is_claimed(c)) continue;
        dma_channel_hw_t *hw=dma_channel_hw_addr(c);
        uint32_t ctrl=hw->ctrl_trig;
        if(!(ctrl&DMA_CH0_CTRL_TRIG_BUSY_BITS) || !(ctrl&DMA_CH0_CTRL_TRIG_EN_BITS)) continue;
        unsigned dreq=(ctrl&DMA_CH0_CTRL_TRIG_TREQ_SEL_BITS)>>DMA_CH0_CTRL_TRIG_TREQ_SEL_LSB;
        if(dreq==spi_get_dreq(spi0,true) && hw->write_addr==fifo) seen_tx=1;
        if(dreq==spi_get_dreq(spi0,false) && hw->read_addr==fifo) seen_rx=1;
    }
    /* The managed caller's root frames remain registered. Native HaBuffers
       independently hold both arrays until operation.Dispose releases them. */
    if(ha_collect(&context)==HA_OK) pending_gc++; else probe_errors++;
}

int main(void)
{
    stdio_init_all();
    int status=ha_context_init(&context,hex_smoke_arena,sizeof(hex_smoke_arena));
    const HexRpSpiPins *spi=&hex_board_devices_config.spi[0];
    if(!status && (spi->sck!=6 || spi->tx!=7 || spi->rx!=4)) status=HEX_RP_ARGUMENT;
    if(!status) status=hex_rp2354_devices_init(&hex_board_devices_config);
    if(!status) status=hex_rp2354_async_bind(&context);
    if(status) while(true) { printf("NilFramework SpiDmaLoopback init=%d ERROR\n",status); sleep_ms(1000); }
    uint32_t iteration=0;
    while(true) {
        seen_tx=seen_rx=max_handles=pending_calls=pending_gc=probe_errors=transferred=0;
        uint32_t before=claimed_channels();
        context.stress_gc=iteration&1u;
        int32_t result=ha_entry(&context,(int32_t)(iteration&INT32_MAX));
        int exception=ha_exception_kind(&context);
        int clean=!context.roots && !context.value_roots && !context.eh_frames && !context.handles;
        int released=claimed_channels()==before;
        int gc=ha_collect(&context);
        int healthy=clean && released && !exception && gc==HA_OK && !probe_errors && result>=0 && result<=1025;
        int dma_ok=seen_tx && seen_rx && max_handles==2 && pending_calls && pending_gc && transferred==1025;
        printf("NilFramework SpiDmaLoopback board=%s iteration=%lu bus=0 hz=1000000 bytes=1025 mismatches=%ld "
            "pending=%u dma_tx=%u dma_rx=%u pinned=%u pending_gc=%u transferred=%u released=%d stress=%lu exception=%d gc=%d %s\n",
            HEX_BOARD_ID,(unsigned long)iteration,(long)result,pending_calls,seen_tx,seen_rx,max_handles,
            pending_gc,transferred,released,(unsigned long)context.stress_gc,exception,gc,
            !healthy || !dma_ok ? "ERROR" : result ? "WAIT_LOOPBACK" : "PASS");
        if(!healthy || !dma_ok) while(true) { sleep_ms(1000); printf("NilFramework SpiDmaLoopback halted ERROR\n"); }
        iteration++;
        sleep_ms(500);
    }
}
