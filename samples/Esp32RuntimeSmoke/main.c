#include "nilframework_runtime.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include <stdalign.h>
#include <stdio.h>
#include "exception_console.h"
static alignas(max_align_t) unsigned char arena[16384];
static HaContext context;
extern int32_t ha_entry(HaContext *);
static void console_byte(unsigned char value){(void)putchar(value);}
void app_main(void){
 int init=ha_context_init(&context,arena,sizeof(arena));
 if(init)while(1){printf("NilFramework ESP32-C6 RuntimeSmoke init=%d FAIL\n",init);vTaskDelay(pdMS_TO_TICKS(1000));}
 size_t live=0,largest=0;uint32_t objects=0;
 for(uint32_t i=0;;i++){
  context.stress_gc=(i&1u)!=0;int result=ha_entry(&context);int exception=ha_exception_kind(&context);
  int roots=!context.roots&&!context.value_roots&&!context.eh_frames&&!context.handles;
  int gc=ha_collect(&context);HaHeapStats stats={0};int heap=ha_heap_stats(&context,&stats);
  if(!i){live=stats.allocated_payload_bytes;largest=stats.largest_free_payload_bytes;objects=stats.objects;}
  int stable=live==stats.allocated_payload_bytes&&largest==stats.largest_free_payload_bytes&&objects==stats.objects;
  int pass=result==255&&!exception&&roots&&gc==HA_OK&&heap==HA_OK&&stable;
  printf("NilFramework ESP32-C6 RuntimeSmoke iteration=%lu checks=%d/255 stress=%u exception=%d roots=%d gc=%d stable=%d %s\n",(unsigned long)i,result,(unsigned)(i&1u),exception,roots,gc,stable,pass?"PASS":"FAIL");
  if(exception){HaObject *original=context.pending_exception;HaStatus saved=context.status;
   if(!((HaException *)original)->message)(void)ha_exception_message(&context,original);
   context.pending_exception=original;context.status=saved;
   printf("NilFramework exception message: ");hex_exception_console_write(&context,console_byte);putchar('\n');}
  if(!pass)while(1)vTaskDelay(pdMS_TO_TICKS(1000));
  vTaskDelay(pdMS_TO_TICKS(1000));
 }
}
