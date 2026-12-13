#include "nilframework_runtime.h"
#include <stdalign.h>
#ifndef EXPECTED_PIN
#error Select a platform pin identity
#endif
static HaContext context;
alignas(max_align_t) static uint8_t arena[32768];
static int opened,value,denied,opens,closes,writes;
extern int32_t ha_entry(HaContext *);
void abort(void){__builtin_trap();}
int32_t hex_gpio_count(void){return 256;}
int32_t hex_gpio_supported(int32_t pin,int32_t mode){return pin>=0 && pin<256 && mode==3;}
int32_t hex_gpio_open(int32_t pin,int32_t mode){if(!hex_gpio_supported(pin,mode))return -2;if(pin!=EXPECTED_PIN){denied++;return -2;}if(opened)return -3;opened=1;opens++;return 0;}
int32_t hex_gpio_mode(int32_t pin,int32_t mode){return pin==EXPECTED_PIN && opened && mode==3?0:-2;}
int32_t hex_gpio_read(int32_t pin){return pin==EXPECTED_PIN && opened?value:-2;}
int32_t hex_gpio_write(int32_t pin,int32_t next){if(pin!=EXPECTED_PIN || !opened)return -2;value=next;writes++;return 0;}
int32_t hex_gpio_irq_configure(int32_t pin,int32_t events){return pin==EXPECTED_PIN && !events?0:-2;}
int32_t hex_gpio_close(int32_t pin){if(pin!=EXPECTED_PIN || !opened)return -2;opened=0;closes++;return 0;}
int run_pins(void){
    opened=value=denied=opens=closes=writes=0;
    if(ha_context_init(&context,arena,sizeof(arena)))return 1;
    context.stress_gc=1;
    for(int i=0;i<10;i++){
        if(ha_entry(&context)!=255 || context.pending_exception || opened)return 2;
        if(ha_collect(&context))return 3;
    }
    if(opens!=10 || closes!=10 || writes!=20 || denied!=10 || context.handles || context.roots)return 4;
    context.statics=NULL;HaHeapStats stats;
    if(ha_collect(&context) || ha_heap_stats(&context,&stats) || stats.objects!=stats.literal_objects)return 5;
    return 0;
}
