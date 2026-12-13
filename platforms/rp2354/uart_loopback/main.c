#include "nilframework_runtime.h"
#include "board_config.h"
#include "nilframework_uart.h"
#include "hardware/uart.h"
#include "pico/stdlib.h"
#include <stdalign.h>
#include <stdio.h>
alignas(max_align_t) static unsigned char hex_smoke_arena[HEX_DEMO_HEAP_BYTES];
static HaContext context;
static int rx_bytes,rx_errors;
void __real_hex_uart_rx(int,int,int);
void __wrap_hex_uart_rx(int token,int byte,int errors){rx_bytes++;rx_errors|=errors;__real_hex_uart_rx(token,byte,errors);}
static int stage;static uint32_t startup_rsr;void uart_probe_stage(int32_t value){stage=value;if(value==3)startup_rsr=uart_get_hw(uart1)->rsr;}
extern int32_t ha_entry(HaContext *,int32_t);
int main(void){
 stdio_init_all();int status=ha_context_init(&context,hex_smoke_arena,sizeof(hex_smoke_arena));
 if(!status)status=hex_rp2354_devices_init(&hex_board_devices_config);
 if(status)while(true){printf("NilFramework UartHardwareLoopback init=%d FAIL\n",status);sleep_ms(1000);}
 static const HexUartRoute route={.unit=1,.tx=4,.rx=5,.rts=-1,.cts=-1};
 const HexUartConfig uart_config={1,&route,1};
 size_t steady=0,largest=0;uint32_t objects=0;
 for(uint32_t i=0;;i++){
  rx_bytes=rx_errors=0;int init=hex_uart_init(&uart_config);
  context.stress_gc=(i&1u)!=0;int value=ha_entry(&context,(int32_t)(i&INT32_MAX));
  int exception=ha_exception_kind(&context);int roots=!context.roots&&!context.value_roots&&!context.eh_frames&&!context.handles;
  int cleanup=hex_uart_deinit();
  int gc=ha_collect(&context);HaHeapStats stats={0};int heap=ha_heap_stats(&context,&stats);
  if(i==0){steady=stats.allocated_payload_bytes;largest=stats.largest_free_payload_bytes;objects=stats.objects;}
  int stable=stats.allocated_payload_bytes==steady&&stats.largest_free_payload_bytes==largest&&stats.objects==objects;
  int pass=value==255&&!exception&&roots&&gc==HA_OK&&heap==HA_OK&&stable&&init==0&&cleanup==0;
  printf("NilFramework UartHardwareLoopback iteration=%lu checks=%d/255 stress=%u exception=%d roots=%d gc=%d heap=%lu objects=%lu largest=%lu stable=%d uart_init=%d cleanup=%d %s\n",(unsigned long)i,value,(unsigned)(i&1u),exception,roots,gc,(unsigned long)steady,(unsigned long)objects,(unsigned long)largest,stable,init,cleanup,pass?"PASS":"FAIL");
  if(!pass)while(true){sleep_ms(1000);printf("UART rx_bytes=%d rx_errors=%d startup_rsr=%lu message=",rx_bytes,rx_errors,(unsigned long)startup_rsr);HaException *ex=(HaException *)context.pending_exception;if(ex && ex->message && ex->message->type->kind==HA_TYPE_STRING){HaSequence *msg=(HaSequence *)ex->message;const uint16_t *chars=(const uint16_t *)(msg+1);for(int m=0;m<msg->length && m<100;m++)putchar(chars[m]<128?(char)chars[m]:'?');}putchar('\n');printf("NilFramework UartHardwareLoopback diagnostic checks=%d exception=%d stage=%d roots=%d init=%d cleanup=%d gc=%d stable=%d FAIL\n",value,exception,stage,roots,init,cleanup,gc,stable);}
  sleep_ms(150);
 }
}
