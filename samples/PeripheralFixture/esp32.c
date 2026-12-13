#include "nilframework_runtime.h"
#include "nilframework_callbacks.h"
#include "nilframework_port_async_managed.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"
#include <stdalign.h>
#include <stdio.h>
#include "exception_console.h"
static alignas(max_align_t) uint8_t arena[16384];
static HaContext context;
HaCallbackRegistry hex_callback_registry;
static TaskHandle_t owner_task;
extern int32_t ha_entry(HaContext *);
extern int hex_board_init(void),hex_board_deinit(void);
static int owner(HaContext *c,void *state){(void)state;return c==&context && !xPortInIsrContext() && xTaskGetCurrentTaskHandle()==owner_task;}
static void console_byte(unsigned char value){(void)putchar(value);}
static void print_exception(void){
 if(context.pending_exception){
  HaObject *original=context.pending_exception;HaStatus saved=context.status;
  if(!((HaException *)original)->message)(void)ha_exception_message(&context,original);
  context.pending_exception=original;context.status=saved;
  printf("NilFramework exception message: ");hex_exception_console_write(&context,console_byte);putchar('\n');}
}
void app_main(void){
 owner_task=xTaskGetCurrentTaskHandle();int result=hex_board_init();
 if(!result)result=ha_context_init(&context,arena,sizeof(arena));
 if(!result)result=ha_callbacks_bind(&context,&hex_callback_registry,owner,NULL);
 if(!result)result=hex_port_async_bind(&context);
 if(!result){context.stress_gc=1;result=ha_entry(&context);}
 int exception=ha_exception_kind(&context);
 printf("NilFramework C6 peripherals result=%d exception=%d\n",result,exception);
 print_exception();
 if(result==255 && !exception && !context.handles && !context.roots && !context.value_roots && !context.eh_frames){
  int status=hex_port_async_unbind();if(!status)status=ha_callbacks_unbind(&context,&hex_callback_registry);if(!status)status=hex_board_deinit();printf("cleanup=%d\n",status);
 }
 for(;;)vTaskDelay(pdMS_TO_TICKS(1000));
}
