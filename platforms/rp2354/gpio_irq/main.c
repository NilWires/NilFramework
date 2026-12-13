#include "nilframework_runtime.h"
#include "board_config.h"
#include "nilframework_devices.h"
#include "pico/stdlib.h"
#include <stdalign.h>
#include <stdio.h>
alignas(max_align_t) static unsigned char hex_smoke_arena[HEX_DEMO_HEAP_BYTES];
static HaContext context;
extern int32_t ha_entry(HaContext *,int32_t);
int main(void){
 stdio_init_all();int status=ha_context_init(&context,hex_smoke_arena,sizeof(hex_smoke_arena));
 if(!status)status=hex_rp2354_devices_init(&hex_board_devices_config);
 if(status)while(true){printf("NilFramework GpioIrqLoopback init=%d FAIL\n",status);sleep_ms(1000);}
 size_t steady=0,largest=0;uint32_t objects=0;
 for(uint32_t i=0;;i++){
  context.stress_gc=(i&1u)!=0;int value=ha_entry(&context,(int32_t)(i&INT32_MAX));
  int exception=ha_exception_kind(&context);int roots=!context.roots&&!context.value_roots&&!context.eh_frames&&!context.handles;
  int gc=ha_collect(&context);HaHeapStats stats={0};int heap=ha_heap_stats(&context,&stats);
  if(i==0){steady=stats.allocated_payload_bytes;largest=stats.largest_free_payload_bytes;objects=stats.objects;}
  int stable=stats.allocated_payload_bytes==steady&&stats.largest_free_payload_bytes==largest&&stats.objects==objects;
  int pass=value==255&&!exception&&roots&&gc==HA_OK&&heap==HA_OK&&stable&&hex_gpio_irq_dropped()==0;
  printf("NilFramework GpioIrqLoopback iteration=%lu checks=%d/255 stress=%u exception=%d roots=%d gc=%d heap=%lu objects=%lu largest=%lu stable=%d dropped=%ld %s\n",(unsigned long)i,value,(unsigned)(i&1u),exception,roots,gc,(unsigned long)steady,(unsigned long)objects,(unsigned long)largest,stable,(long)hex_gpio_irq_dropped(),pass?"PASS":"FAIL");
  if(!pass)while(true){sleep_ms(1000);printf("NilFramework GpioIrqLoopback halted FAIL\n");}
  sleep_ms(100);
 }
}
