#include "nilframework_runtime.h"
#include <stdalign.h>
#include <limits.h>
enum { PINS=160, CAPACITY=32 };
typedef struct {int pin,edge,generation;int64_t timestamp;} Event;
static Event events[CAPACITY];
static int opened[PINS],masks[PINS],generations[PINS],serial,head,count,dropped,fail_irq;
static int64_t now;
static HaContext context;
alignas(max_align_t) static uint8_t arena[65536];
extern int32_t ha_entry(HaContext *);
void abort(void){__builtin_trap();}
int32_t hex_gpio_count(void){return PINS;}
int32_t hex_gpio_supported(int32_t p,int32_t mode){return p>=0 && p<PINS && mode>=0 && mode<8;}
int32_t hex_gpio_open(int32_t p,int32_t mode){if(!hex_gpio_supported(p,mode)||opened[p])return -1;opened[p]=1;return 0;}
int32_t hex_gpio_close(int32_t p){if(p<0||p>=PINS||!opened[p])return -1;opened[p]=masks[p]=0;return 0;}
int32_t hex_gpio_irq_configure(int32_t p,int32_t mask){if(fail_irq){fail_irq=0;return -1;}if(p<0||p>=PINS||!opened[p]||mask<0||mask>3||serial==INT_MAX)return -1;masks[p]=mask;return generations[p]=++serial;}
int32_t model_mask(int32_t p){return masks[p];}
void model_fail_irq(void){fail_irq=1;}
void model_advance_ticks(int64_t ticks){if(ticks<0 || now>INT64_MAX-ticks)__builtin_trap();now+=ticks;}
int64_t hex_clock_ticks(void){return now;}
void model_edge(int32_t p,int32_t edge){if(p<0||p>=PINS||!opened[p]||(edge!=1&&edge!=2))__builtin_trap();if(!(masks[p]&edge))return;if(count==CAPACITY){dropped++;return;}events[(head+count++)%CAPACITY]=(Event){p,edge,generations[p],now};}
int32_t hex_gpio_irq_poll_timed(int32_t *p,int32_t *edge,int32_t *generation,int64_t *timestamp){while(count){Event e=events[head];head=(head+1)%CAPACITY;count--;if(masks[e.pin]&&generations[e.pin]==e.generation){*p=e.pin;*edge=e.edge;*generation=e.generation;*timestamp=e.timestamp;return 1;}}return 0;}
int32_t hex_gpio_irq_dropped(void){return dropped;}
void model_collect(void){if(ha_collect(&context)!=HA_OK)__builtin_trap();}
int run_gpio_events(void){
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;
    context.stress_gc=1;size_t baseline=0;
    for(int iteration=0;iteration<3;iteration++){
        int result=ha_entry(&context);if(context.pending_exception)return 100+ha_exception_kind(&context);if(result!=255)return result+1000;
        for(int p=0;p<PINS;p++)if(opened[p]||masks[p])return 2;
        if(fail_irq||context.roots||context.value_roots||context.handles||context.eh_frames)return 3;
        HaHeapStats stats;if(ha_collect(&context)!=HA_OK||ha_heap_stats(&context,&stats)!=HA_OK)return 4;
        if(iteration && baseline!=stats.allocated_payload_bytes)return 5;baseline=stats.allocated_payload_bytes;
    }
    context.statics=NULL;HaHeapStats stats;if(ha_collect(&context)!=HA_OK||ha_heap_stats(&context,&stats)!=HA_OK||stats.objects!=stats.literal_objects)return 6;
    return 0;
}
