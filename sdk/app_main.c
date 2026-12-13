#include "nilframework_marshalling.h"
#include <stdalign.h>
#ifdef HA_USB_DEBUG
#include "usb_debug.h"
#endif
#ifdef HA_APP_DIAGNOSTIC_HANDLES
#include "nilframework_stacktrace.h"
#endif
#ifdef HA_APP_FAULT_LOG
#include "nilframework_fault.h"
#endif
#ifndef HA_APP_HEAP_BYTES
#define HA_APP_HEAP_BYTES 16384
#endif
#ifndef HA_APP_STRESS_GC
#define HA_APP_STRESS_GC 0
#endif
#ifndef HA_APP_NATIVE_CALLBACKS
#define HA_APP_NATIVE_CALLBACKS 1
#endif
#ifdef NILFRAMEWORK_RP2354
#if HA_APP_NATIVE_CALLBACKS
#include "nilframework_rp2354_callbacks.h"
#endif
#ifdef NILFRAMEWORK_CONFIGURED_BOARD
#include "board_config.h"
#endif
#ifdef HA_APP_DEVICE_TASKS
#include "nilframework_rp2354_async_managed.h"
#endif
#include "pico/stdlib.h"
#ifdef HA_APP_SYSTEM
#include "nilframework_system.h"
#endif
#ifdef HA_APP_UART
#include "nilframework_uart.h"
extern const HexUartConfig hex_board_uart_config;
#endif
#ifdef HA_APP_ANALOG
#include "nilframework_analog.h"
extern const HexAnalogConfig hex_board_analog_config;
#endif
#ifdef HA_APP_USB_DIAGNOSTICS
#include <stdio.h>
#include "pico/stdio_usb.h"
#endif
#else
#if HA_APP_NATIVE_CALLBACKS
static int model_owner(HaContext *c,void *state) {(void)c;(void)state;return 1;}
#endif
#endif
alignas(max_align_t) static uint8_t heap[HA_APP_HEAP_BYTES];
HaContext hex_app_context;
#if HA_APP_NATIVE_CALLBACKS
HaCallbackRegistry hex_callback_registry;
#endif
volatile int32_t hex_app_status,hex_app_result;
#ifdef HA_APP_ENTRY_VOID
extern void ha_entry(HaContext *);
#else
extern int32_t ha_entry(HaContext *);
#endif
int32_t hex_app_run_once(void) {
    hex_app_status=0;
    if(ha_context_init(&hex_app_context,heap,sizeof(heap))!=HA_OK){hex_app_status=1;return 0;}
    hex_app_context.stress_gc=HA_APP_STRESS_GC;
#if defined(NILFRAMEWORK_RP2354) && defined(HA_APP_SYSTEM)
    if(hex_rp2354_system_init(0)){hex_app_status=13;return 0;}
#endif
#if defined(NILFRAMEWORK_RP2354) && defined(NILFRAMEWORK_CONFIGURED_BOARD)
    if(hex_rp2354_devices_init(&hex_board_devices_config)){hex_app_status=7;return 0;}
#ifdef HA_APP_ANALOG
    if(hex_analog_init(&hex_board_analog_config)){hex_app_status=9;return 0;}
#endif
#ifdef HA_APP_UART
    if(hex_uart_init(&hex_board_uart_config)){hex_app_status=11;return 0;}
#endif
#endif
#if HA_APP_NATIVE_CALLBACKS
#ifdef NILFRAMEWORK_RP2354
    int status=hex_rp2354_callbacks_bind(&hex_app_context,&hex_callback_registry);
#else
    int status=ha_callbacks_bind(&hex_app_context,&hex_callback_registry,model_owner,NULL);
#endif
    if(status){hex_app_status=2;return 0;}
#endif
#if defined(NILFRAMEWORK_RP2354) && defined(HA_APP_DEVICE_TASKS)
    if(hex_rp2354_async_bind(&hex_app_context)){hex_app_status=5;return 0;}
#endif
#ifdef HA_APP_ENTRY_VOID
    ha_entry(&hex_app_context);hex_app_result=0;
#else
    hex_app_result=ha_entry(&hex_app_context);
#endif
    if(hex_app_context.pending_exception){hex_app_status=100+ha_exception_kind(&hex_app_context);
#ifdef HA_APP_FAULT_LOG
        hex_fault_note(HEX_FAULT_MANAGED,ha_exception_kind(&hex_app_context),0,0,0);
#endif
        return hex_app_result;}
    int live_handles=0;
    for(HaHandle *handle=hex_app_context.handles;handle;handle=handle->next){
#ifdef HA_APP_DIAGNOSTIC_HANDLES
        if(hex_trace_handle(handle))continue;
#endif
        live_handles=1;break;
    }
    if(hex_app_context.roots || hex_app_context.value_roots || hex_app_context.eh_frames || live_handles){hex_app_status=3;return hex_app_result;}
#if defined(NILFRAMEWORK_RP2354) && defined(HA_APP_DEVICE_TASKS)
    if(hex_rp2354_async_unbind()){hex_app_status=6;return hex_app_result;}
#endif
#if HA_APP_NATIVE_CALLBACKS
    if(ha_callbacks_unbind(&hex_app_context,&hex_callback_registry)){hex_app_status=4;return hex_app_result;}
#endif
#if defined(NILFRAMEWORK_RP2354) && defined(NILFRAMEWORK_CONFIGURED_BOARD)
#ifdef HA_APP_ANALOG
    if(hex_analog_deinit()){hex_app_status=10;return hex_app_result;}
#endif
#ifdef HA_APP_UART
    if(hex_uart_deinit()){hex_app_status=12;return hex_app_result;}
#endif
    if(hex_rp2354_devices_deinit()){hex_app_status=8;return hex_app_result;}
#endif
    return hex_app_result;
}
#ifdef NILFRAMEWORK_RP2354
/* The text of the managed Console and Debug classes: the USB serial port, when the project has
   it (NilFrameworkUsbDiagnostics or USB debugging). Returns the number of bytes taken, or a
   negative value when there is no console; the managed side then keeps the text. Text written
   while no host has the port open is dropped by the SDK. */
int32_t hex_console_write(const uint8_t *text,int32_t count) {
    if(!text || count<0)return -22;
#ifdef HA_APP_USB_DIAGNOSTICS
    size_t written=fwrite(text,1,(size_t)count,stdout);fflush(stdout);
    return (int32_t)written;
#else
    return -6;
#endif
}
int main(void) {
#ifdef HA_APP_USB_DIAGNOSTICS
    stdio_init_all();
#ifdef HA_USB_DEBUG
    ha_usb_debug_init();
#endif
    absolute_time_t wait=make_timeout_time_ms(3000);
    while(!stdio_usb_connected() && !time_reached(wait))sleep_ms(10);
    for(;;){
        int result=hex_app_run_once();HaHeapStats before={0},after={0};
        int stats=ha_heap_stats(&hex_app_context,&before);
        int collected=stats==HA_OK?ha_collect(&hex_app_context):HA_BAD_ARGUMENT;
        if(collected==HA_OK)collected=ha_heap_stats(&hex_app_context,&after);
        printf("NILFRAMEWORK_SYSTEM result=%ld status=%ld gc=%ld before=%lu live=%lu objects=%lu allocations=%lu collections=%lu\n",
            (long)result,(long)hex_app_status,(long)collected,(unsigned long)before.allocated_payload_bytes,
            (unsigned long)after.allocated_payload_bytes,(unsigned long)after.objects,
            (unsigned long)after.allocations,(unsigned long)after.collections);
        sleep_ms(1000);
    }
#else
    hex_app_run_once();for(;;)tight_loop_contents();
#endif
}
#else
void abort(void) {__builtin_trap();}
int __aeabi_idiv0(int x) {(void)x;__builtin_trap();}
int64_t __aeabi_ldiv0(int64_t x) {(void)x;__builtin_trap();}
#endif
