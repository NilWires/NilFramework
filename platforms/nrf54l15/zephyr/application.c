#include "nilframework_runtime.h"
#include "nilframework_callbacks.h"
#include <stdalign.h>
#include <zephyr/kernel.h>
#include <zephyr/sys/printk.h>
#ifndef HA_APP_HEAP_BYTES
#define HA_APP_HEAP_BYTES 16384
#endif
#ifndef HA_APP_NATIVE_CALLBACKS
#define HA_APP_NATIVE_CALLBACKS 1
#endif
/* Collection before every allocation is a test aid; the project asks for it with NilFrameworkStressGc. */
#ifndef HA_APP_STRESS_GC
#define HA_APP_STRESS_GC 0
#endif
static alignas(max_align_t) unsigned char arena[HA_APP_HEAP_BYTES];
HaContext hex_app_context;
volatile int32_t hex_app_result,hex_app_status;
extern int nilframework_nrf_board_init(void);
#ifdef HX_DEVICE_ENTRY_VOID
extern void ha_entry(HaContext*);
#else
extern int32_t ha_entry(HaContext*);
#endif
#if HA_APP_NATIVE_CALLBACKS
HaCallbackRegistry hex_callback_registry;
static k_tid_t owner_thread;
static int owner(HaContext *c,void *unused){(void)unused;return c==&hex_app_context && !k_is_in_isr() && k_current_get()==owner_thread;}
#endif
int main(void){
    hex_app_status=nilframework_nrf_board_init();
    if(!hex_app_status)hex_app_status=ha_context_init(&hex_app_context,arena,sizeof(arena));
#if HA_APP_NATIVE_CALLBACKS
    owner_thread=k_current_get();
    if(!hex_app_status)hex_app_status=ha_callbacks_bind(&hex_app_context,&hex_callback_registry,owner,NULL);
#endif
    if(!hex_app_status){
        hex_app_context.stress_gc=HA_APP_STRESS_GC;
#ifdef HX_DEVICE_ENTRY_VOID
        ha_entry(&hex_app_context);hex_app_result=0;
#else
        hex_app_result=ha_entry(&hex_app_context);
#endif
        hex_app_status=ha_exception_kind(&hex_app_context);
    }
    printk("NilFramework C#/GC result=%d status=%d\n",hex_app_result,hex_app_status);
    for(;;)k_msleep(1000);
}
