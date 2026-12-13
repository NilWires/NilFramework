#include "nilframework_rp2354_async_managed.h"
#include "board_config.h"
#include "hardware/dma.h"
#include "hardware/spi.h"
#include "hardware/gpio.h"
#include "hardware/clocks.h"
#include "hardware/sync.h"
#include "hardware/structs/m33.h"
#include "pico/stdlib.h"
#include <stdalign.h>
#include <stdio.h>
alignas(max_align_t) static unsigned char hex_smoke_arena[HEX_DEMO_HEAP_BYTES];
static HaContext context;
static uint32_t iteration,baseline_claims,observed,perf_irq,perf_mask,perf_value;
static unsigned errors,starts,cancels,timeouts,restarts,disposes,releases,pending_gc,seen_tx,seen_rx,perf_errors;
static bool timing;
extern int32_t ha_entry(HaContext *,int32_t);
static uint32_t claims(void) {
    uint32_t r=0;
    for(uint c=0;c<NUM_DMA_CHANNELS;c++) if(dma_channel_is_claimed(c)) r|=1u<<c;
    return r;
}
static unsigned handles(void) {
    unsigned n=0; for(HaHandle *h=context.handles;h;h=h->next) n++; return n;
}
static bool stopped(void) {
    if(claims()!=baseline_claims) return false;
    for(uint c=0;c<NUM_DMA_CHANNELS;c++) if(observed&(1u<<c))
        if(dma_channel_hw_addr(c)->ctrl_trig&(DMA_CH0_CTRL_TRIG_BUSY_BITS|DMA_CH0_CTRL_TRIG_EN_BITS)) return false;
    return true;
}
void hex_recovery_probe(int32_t phase)
{
    if(phase==0) {
        starts++;
        uint32_t mask=claims()&~baseline_claims;
        observed|=mask;
        if(__builtin_popcount(mask)!=2 || handles()!=2) errors++;
        uintptr_t fifo=(uintptr_t)&spi_get_hw(spi0)->dr;
        for(uint c=0;c<NUM_DMA_CHANNELS;c++) if(mask&(1u<<c)) {
            dma_channel_hw_t *hw=dma_channel_hw_addr(c); uint32_t ctrl=hw->ctrl_trig;
            unsigned dreq=(ctrl&DMA_CH0_CTRL_TRIG_TREQ_SEL_BITS)>>DMA_CH0_CTRL_TRIG_TREQ_SEL_LSB;
            if(ctrl&DMA_CH0_CTRL_TRIG_BUSY_BITS) {
                if(dreq==spi_get_dreq(spi0,true) && hw->write_addr==fifo) seen_tx=1;
                if(dreq==spi_get_dreq(spi0,false) && hw->read_addr==fifo) seen_rx=1;
            }
        }
        return;
    }
    if(phase==4) {
        if(handles()!=2 || ha_collect(&context)!=HA_OK) errors++;
        else pending_gc++;
        return;
    }
    if(!stopped()) errors++;
    if(phase==2 || phase==13) { if(handles()!=0) errors++; }
    else if(handles()!=2) errors++;
    if(phase==10) cancels++;
    else if(phase==11) timeouts++;
    else if(phase==12) restarts++;
    else if(phase==13) disposes++;
    else if(phase==2) releases++;
    else errors++;
    if(ha_collect(&context)!=HA_OK) errors++;
}
uint32_t hex_bench_start(void) {
    perf_irq=save_and_disable_interrupts(); timing=true;
    __dsb(); __isb(); return m33_hw->dwt_cyccnt;
}
uint32_t hex_bench_stop(uint32_t start) {
    __dsb(); uint32_t elapsed=m33_hw->dwt_cyccnt-start;
    timing=false; restore_interrupts(perf_irq); return elapsed;
}
int32_t hex_bench_gpio_sdk(int count) {
    for(int i=0;i<count;i++) gpio_put(25,i&1);
    return 0;
}
void hex_bench_report(int32_t kind,int32_t count,uint32_t cycles,uint32_t value) {
    if(kind<0 || kind>7 || !cycles) { perf_errors++; return; }
    if(kind==0) perf_value=value;
    if((kind<3 && value!=perf_value) || (kind>=3 && value!=1)) perf_errors++;
    perf_mask|=1u<<kind;
    printf("NilFramework Perf iteration=%lu kind=%ld n=%ld cycles=%lu value=%lu cpu_hz=%lu %s\n",
        (unsigned long)iteration,(long)kind,(long)count,(unsigned long)cycles,
        (unsigned long)value,(unsigned long)clock_get_hz(clk_sys),perf_errors ? "FAIL" : "PASS");
}
int main(void)
{
    stdio_init_all();
    int status=ha_context_init(&context,hex_smoke_arena,sizeof(hex_smoke_arena));
    if(!status && hex_board_devices_config.spi_timeout_us!=100000) status=HEX_RP_ARGUMENT;
    if(!status) status=hex_rp2354_devices_init(&hex_board_devices_config);
    if(!status) status=hex_rp2354_async_bind(&context);
    m33_hw->demcr|=M33_DEMCR_TRCENA_BITS;
    m33_hw->dwt_ctrl|=M33_DWT_CTRL_CYCCNTENA_BITS;
    uint32_t first=m33_hw->dwt_cyccnt;
    for(volatile int n=0;n<100;n++) __asm volatile("nop");
    if(m33_hw->dwt_cyccnt==first) status=-99;
    if(status) while(true) { printf("NilFramework SpiDmaRecovery init=%d ERROR\n",status); sleep_ms(1000); }
    HaHeapStats baseline={0};
    while(true) {
        errors=starts=cancels=timeouts=restarts=disposes=releases=pending_gc=seen_tx=seen_rx=perf_errors=0;
        observed=perf_mask=0; baseline_claims=claims(); context.stress_gc=iteration&1u;
        int result=ha_entry(&context,(int32_t)(iteration&INT32_MAX));
        if(timing) { restore_interrupts(perf_irq); timing=false; errors++; }
        int exception=ha_exception_kind(&context);
        int gc=ha_collect(&context); HaHeapStats heap={0};
        int stats=ha_heap_stats(&context,&heap);
        if(iteration==0) baseline=heap;
        int stable=heap.allocated_payload_bytes==baseline.allocated_payload_bytes && heap.objects==baseline.objects &&
            heap.free_payload_bytes==baseline.free_payload_bytes && heap.largest_free_payload_bytes==baseline.largest_free_payload_bytes;
        int clean=!context.roots && !context.value_roots && !context.eh_frames && !context.handles && stopped();
        int perf_ok=!perf_errors && perf_mask==((iteration&15u)==0 ? 255u : 0u);
        int passed=!result && !exception && !gc && !stats && clean && stable && perf_ok && !errors &&
            starts==6 && cancels==1 && timeouts==1 && restarts==3 && disposes==1 && releases==6 && pending_gc && seen_tx && seen_rx;
        printf("NilFramework SpiDmaRecovery iteration=%lu result=%d cancel=%u timeout=%u dispose=%u restart=%u releases=%u "
            "dma_tx=%u dma_rx=%u handles=%u stopped=%d heap=%lu objects=%lu largest=%lu stable=%d stress=%lu exception=%d gc=%d errors=%u %s\n",
            (unsigned long)iteration,result,cancels,timeouts,disposes,restarts,releases,seen_tx,seen_rx,handles(),stopped(),
            (unsigned long)heap.allocated_payload_bytes,(unsigned long)heap.objects,(unsigned long)heap.largest_free_payload_bytes,
            stable,(unsigned long)context.stress_gc,exception,gc,errors,passed ? "PASS" : "FAIL");
        if(!passed) while(true) { sleep_ms(1000); printf("NilFramework SpiDmaRecovery halted FAIL\n"); }
        iteration++; sleep_ms(10);
    }
}
