#include "nilframework_callbacks.h"
#include <stdalign.h>
alignas(max_align_t) static uint8_t arena[131072];
static HaContext context;
HaCallbackRegistry hex_callback_registry;
#ifdef TASK_DEVICE_MODEL
#include "nilframework_rp2354_async_managed.h"
extern void device_simulator_reset(void);
extern int device_simulator_finish(void);
#endif
static int allowed(HaContext *c,void *state){(void)c;(void)state;return 1;}
extern int32_t ha_entry(HaContext *);
uint16_t task_test_error[128];
void task_model_collect(void){if(ha_collect(&context)!=HA_OK)__builtin_trap();}
int32_t task_model_handles(void){int32_t count=0;for(HaHandle *h=context.handles;h;h=h->next)count++;return count;}
static HaHandle pressure_handles[128];
static HaType pressure_types[128];
static unsigned pressure_count;
void task_model_pressure(int32_t budget) {
    if(pressure_count || budget<0 || ha_collect(&context)!=HA_OK)__builtin_trap();
    for(unsigned i=0;i<128;i++) {
        HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap();
        if(stats.free_payload_bytes<=(size_t)budget || stats.largest_free_payload_bytes<sizeof(HaObject))return;
        size_t bytes=stats.free_payload_bytes-(size_t)budget;
        if(bytes>stats.largest_free_payload_bytes)bytes=stats.largest_free_payload_bytes;
        if(bytes<sizeof(HaObject))return;
        pressure_types[i]=(HaType){HA_RUNTIME_ABI,(uint32_t)bytes,0,NULL,HA_TYPE_FIXED,0,NULL};
        HaObject *object=ha_alloc(&context,&pressure_types[i]);
        if(!object || ha_handle_acquire(&context,&pressure_handles[i],object)!=HA_OK)__builtin_trap();
        pressure_count++;
    }
    __builtin_trap();
}
void task_model_unpressure(void) {
    while(pressure_count)if(ha_handle_release(&context,&pressure_handles[--pressure_count])!=HA_OK)__builtin_trap();
    if(ha_collect(&context)!=HA_OK)__builtin_trap();
}
int32_t run_tasks(void) {
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1000;
    context.stress_gc=1;
    if(ha_callbacks_bind(&context,&hex_callback_registry,allowed,NULL))return 1001;
    size_t baseline=0;
    for(int i=0;i<2;i++) {
#ifdef TASK_DEVICE_MODEL
        device_simulator_reset();
        if(hex_rp2354_async_bind(&context))return 1007;
#endif
        int result=ha_entry(&context);if(context.pending_exception){
            HaSequence *text=(HaSequence *)ha_exception_message(&context,context.pending_exception);
            for(int j=0;text && j<text->length && j<127;j++)task_test_error[j]=((uint16_t *)(text+1))[j];
            return 1100+ha_exception_kind(&context);
        }
        if(result!=255)return result;
#ifdef TASK_DEVICE_MODEL
        if(device_simulator_finish())return 1008;
#endif
        if(context.roots || context.value_roots || context.handles || context.eh_frames)return 1002;
        HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 1003;
        if(i && stats.allocated_payload_bytes!=baseline)return 1004;baseline=stats.allocated_payload_bytes;
    }
    if(ha_callbacks_unbind(&context,&hex_callback_registry))return 1005;
    context.statics=NULL;HaHeapStats stats;
    if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 1006;
    return 0;
}
#ifndef TASK_DEVICE_MODEL
static int64_t ticks;
int64_t hex_clock_ticks(void){return ticks;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms<0)return -1;ticks+=(int64_t)ms*10000;return 0;}
void task_model_advance(int32_t milliseconds){ticks+=(int64_t)milliseconds*10000;}
int32_t hex_gpio_irq_poll(int32_t *pin,int32_t *edge,int32_t *generation){(void)pin;(void)edge;(void)generation;return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *timestamp){(void)timestamp;return hex_gpio_irq_poll(pin,edge,generation);}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t pin){(void)pin;return -1;}
int32_t hex_managed_async_poll(int32_t ticket,int32_t *state,int32_t *result,int32_t *count){(void)ticket;(void)state;(void)result;(void)count;return -1;}
int32_t hex_managed_async_cancel(int32_t ticket){(void)ticket;return -1;}
int32_t hex_managed_async_release(int32_t ticket){(void)ticket;return -1;}
#endif
void abort(void){__builtin_trap();}
int __aeabi_idiv0(int x){(void)x;__builtin_trap();}
int64_t __aeabi_ldiv0(int64_t x){(void)x;__builtin_trap();}
