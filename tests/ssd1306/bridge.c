#define run_bmp280 ssd_inner
#include "../bmp280/bridge.c"
uint16_t task_test_error[128];
int run_ssd1306(void){
 int result=ssd_inner();
 if(context.pending_exception){
  HaSequence *message=(HaSequence *)ha_exception_message(&context,context.pending_exception);
  int n=message?ha_sequence_length(&context,message):0;
  if(n>127)n=127;
  for(int i=0;i<n;i++)task_test_error[i]=(uint16_t)ha_string_char(&context,message,i);
  task_test_error[n]=0;
 }
 return result;
}
