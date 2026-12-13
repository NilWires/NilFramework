/* File/CLI-built BSP workload. Hardware execution is a separate acceptance step. */
#include "board_config.h"
#include "nilframework_stm32_hal.h"
#include "nilframework_runtime.h"
#include "nilframework_callbacks.h"
#include "nilframework_port_async_managed.h"
#include <stdalign.h>
#ifdef HA_USB_DEBUG
#include "usb_debug.h"
#endif
#ifndef HEX_SMOKE_HEAP
#define HEX_SMOKE_HEAP 8192
#endif
#ifndef HX_BOARD_DEVICE_TASKS
#define HX_BOARD_DEVICE_TASKS 0
#endif
static alignas(max_align_t) unsigned char arena[HEX_SMOKE_HEAP];
HaContext hex_app_context;
#if HX_BOARD_DEVICE_TASKS
HaCallbackRegistry hex_callback_registry;
static int owner(HaContext *c,void *unused){(void)unused;return c==&hex_app_context && !__get_IPSR() && !__get_PRIMASK();}
#endif
static int blocked;
volatile int32_t hex_stm32_smoke_result,hex_stm32_smoke_status;
#ifdef HX_DEVICE_ENTRY_VOID
extern void ha_entry(HaContext *);
#else
extern int32_t ha_entry(HaContext *);
#endif
void abort(void){__builtin_trap();}
int __aeabi_idiv0(int value){(void)value;__builtin_trap();}
long long __aeabi_ldiv0(long long value){(void)value;__builtin_trap();}
extern void (*__preinit_array_start[])(void),(*__preinit_array_end[])(void);
extern void (*__init_array_start[])(void),(*__init_array_end[])(void);
void __libc_init_array(void)
{
    for(void(**f)(void)=__preinit_array_start;f<__preinit_array_end;f++)(*f)();
    for(void(**f)(void)=__init_array_start;f<__init_array_end;f++)(*f)();
}
int hex_stm32_smoke_run(void)
{
    if(blocked)return 0;
    blocked=1;hex_stm32_smoke_status=0;
    if(hex_board_init()){hex_stm32_smoke_status=1;return 0;}
    if(ha_context_init(&hex_app_context,arena,sizeof(arena))!=HA_OK){hex_stm32_smoke_status=2;return 0;}
    /* The board fixtures collect before every allocation to find rooting errors. An application
       does that only when its project asks for it with NilFrameworkStressGc. */
#if defined(HX_DEVICE_APPLICATION) && defined(HA_APP_STRESS_GC)
    hex_app_context.stress_gc=HA_APP_STRESS_GC;
#else
    hex_app_context.stress_gc=1;
#endif
#if HX_BOARD_DEVICE_TASKS
    if(ha_callbacks_bind(&hex_app_context,&hex_callback_registry,owner,NULL)!=HA_CALLBACK_OK){hex_stm32_smoke_status=3;return 0;}
    if(hex_port_async_bind(&hex_app_context)){hex_stm32_smoke_status=4;return 0;}
#endif
#ifdef HA_USB_DEBUG
    ha_usb_debug_init();
#endif
#ifdef HX_DEVICE_ENTRY_VOID
    ha_entry(&hex_app_context);hex_stm32_smoke_result=0;
#else
    hex_stm32_smoke_result=ha_entry(&hex_app_context);
#endif
    if(hex_app_context.pending_exception){hex_stm32_smoke_status=100+ha_exception_kind(&hex_app_context);return 0;}
    if(hex_app_context.roots || hex_app_context.value_roots || hex_app_context.eh_frames || hex_app_context.handles){hex_stm32_smoke_status=5;return 0;}
#if HX_BOARD_DEVICE_TASKS
    if(hex_port_async_unbind()){hex_stm32_smoke_status=6;return 0;}
    if(ha_callbacks_unbind(&hex_app_context,&hex_callback_registry)!=HA_CALLBACK_OK){hex_stm32_smoke_status=7;return 0;}
#endif
    if(hex_board_deinit()){hex_stm32_smoke_status=8;return 0;}
    blocked=0;return hex_stm32_smoke_result;
}
/* Restart into the chip's system-memory bootloader without a probe or BOOT0.
 * The request survives one system reset in a RAM word of its own: the linker
 * script ends the RAM region 8 bytes early and the word sits just above the
 * stack top, so neither the startup code, the C library heap nor the stack
 * touches it. Two earlier places failed on H7 hardware: the word after .bss
 * is where the library heap starts, and the first word of RAM came back from
 * a reset holding a foreign value. It is consumed at the very start of main, before clocks or
 * peripherals are touched, so the bootloader starts from the same state as
 * after a hardware reset. Builds whose linker script has no such word keep
 * the old location. */
#if defined(NILFRAMEWORK_STM32_H7)
#define HEX_STM32_SYSTEM_MEMORY 0x1ff09800u
#else
#define HEX_STM32_SYSTEM_MEMORY 0x1fff0000u
#endif
#define HEX_STM32_LOADER_REQUEST 0x4e464c44u
extern uint32_t _ebss __attribute__((weak));
extern uint32_t hex_loader_request __attribute__((weak));
static volatile uint32_t *loader_request(void){return (volatile uint32_t *)(&hex_loader_request?&hex_loader_request:&_ebss);}
#ifdef NILFRAMEWORK_BOOTER
/* Linked behind the NilFramework bootloader: the loader to restart into is
 * that one. It reads the request from the last word of RAM, which its own
 * stack never covers. The application's RAM region ends 8 bytes early, so that
 * word is the second of the two words above this image's stack top. */
#define HEX_STM32_BOOTER_REQUEST 0x4e464254u
extern uint32_t _estack;
#endif
void hex_stm32_enter_system_loader(void)
{
#ifdef NILFRAMEWORK_BOOTER
    __disable_irq();
    *(volatile uint32_t *)(&hex_loader_request?&hex_loader_request+1:&_estack-1)=HEX_STM32_BOOTER_REQUEST;
    __DSB();
    NVIC_SystemReset();
#endif
    volatile uint32_t *request=loader_request();
    if(!request)return;
    *request=HEX_STM32_LOADER_REQUEST;
    /* On H7 hardware the last RAM write before a reset was sometimes lost (about
     * one restart in five came back without the request); a following write to
     * the spare word next to it made every restart keep it. */
    request[1]=0;
    __DSB();
#if defined(__DCACHE_PRESENT) && __DCACHE_PRESENT
    /* The system loader that started this image may have left the data cache on;
     * without this the request stays in the cache and the reset discards it. */
    if(SCB->CCR&SCB_CCR_DC_Msk)SCB_CleanDCache();
#endif
    NVIC_SystemReset();
}
static void system_loader_check(void)
{
    volatile uint32_t *request=loader_request();
    if(!request || *request!=HEX_STM32_LOADER_REQUEST)return;
    *request=0;
#if defined(__arm__)
    const uint32_t *vectors=(const uint32_t *)HEX_STM32_SYSTEM_MEMORY;
    uint32_t stack=vectors[0],entry=vectors[1];
    __asm__ volatile("msr msp, %0; bx %1"::"r"(stack),"r"(entry));
    for(;;){}
#endif
}
#ifdef HA_USB_DEBUG
/* After the entry method returns the agent must stay reachable: the host
 * still identifies the board and asks it to restart into its loader. */
#define HA_USB_NATIVE_DEBUG 1
#include "native_points.h"
static void idle(void){for(;;){HA_USB_NATIVE_POINT(ha_np_idle);__WFI();}}
#else
static void idle(void){for(;;)__WFI();}
#endif
#ifdef HX_DEVICE_APPLICATION
extern void hex_device_log_result(int,int);
int main(void){system_loader_check();hex_stm32_smoke_run();hex_device_log_result(hex_stm32_smoke_result,hex_stm32_smoke_status);idle();}
#else
int main(void){system_loader_check();hex_stm32_smoke_run();idle();}
#endif
