#include "nilframework_callbacks.h"
#include "nilframework_port.h"
#include <stdalign.h>
static alignas(max_align_t) uint8_t arena[131072];
static HaContext context;
uint16_t task_test_error[128];
HaCallbackRegistry hex_callback_registry;
extern int ha_entry(HaContext *);
extern int hex_ot_test_finish(void);
static int guard=1;
static int owner(HaContext *c,void *s){(void)c;(void)s;return guard;}
extern int ot_model_receive(int,int);
int hex_ot_test_receive(int length,int value){size_t allocations=context.allocations,collections=context.collections;guard=0;int result=ot_model_receive(length,value);guard=1;if(allocations!=context.allocations || collections!=context.collections)__builtin_trap();return result;}
int hex_ot_test_collect(void){return ha_collect(&context);}
int run_openthread(void) {
    if(ha_context_init(&context,arena,sizeof(arena)))return 1000;
    context.stress_gc=1;
    if(ha_callbacks_bind(&context,&hex_callback_registry,owner,NULL))return 1001;
    HxPortConfig config={.pin_count=31,.allowed={0x4c0},.timeout_ms=100};
    config.spi[0]=config.spi[1]=(HxSpiBus){.sck=-1,.mosi=-1,.miso=-1};
    config.i2c[0]=(HxI2cBus){.sda=6,.scl=7,.speed=1};config.i2c[1]=(HxI2cBus){.sda=-1,.scl=-1};
    if(hex_port_init(&config))return 1002;
    size_t baseline=0;
    for(int i=0;i<2;i++) {
        int result=ha_entry(&context);if(context.pending_exception){HaSequence *s=(HaSequence *)ha_exception_message(&context,context.pending_exception);for(int j=0;s && j<s->length && j<127;j++)task_test_error[j]=((uint16_t *)(s+1))[j];return 1100+ha_exception_kind(&context);}
        if(result!=255)return result;
        if(hex_ot_test_finish() || context.roots || context.value_roots || context.handles || context.eh_frames)return 1003;
        HaHeapStats stats;if(ha_collect(&context) || ha_heap_stats(&context,&stats))return 1004;
        if(i && baseline!=stats.allocated_payload_bytes)return 1005;baseline=stats.allocated_payload_bytes;
    }
    if(hex_port_deinit() || ha_callbacks_unbind(&context,&hex_callback_registry))return 1006;
    context.statics=NULL;HaHeapStats stats;
    if(ha_collect(&context) || ha_heap_stats(&context,&stats) || stats.objects!=stats.literal_objects)return 1007;
    return 0;
}
void abort(void){__builtin_trap();}
int __aeabi_idiv0(int x){(void)x;__builtin_trap();}
int64_t __aeabi_ldiv0(int64_t x){(void)x;__builtin_trap();}
