/* Pure managed smoke, all peripheral routes disabled. No board pin guesses. */
#include "nilframework_stm32_hal.h"
#include "nilframework_port.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
#ifndef HEX_SMOKE_HEAP
#define HEX_SMOKE_HEAP 8192
#endif
static alignas(max_align_t) uint8_t arena[HEX_SMOKE_HEAP];
static HaContext context;
volatile int32_t hex_stm32_smoke_result,hex_stm32_smoke_status;
extern int32_t ha_entry(HaContext*);
/* Managed arithmetic checks division before native helpers. A native invariant
   failure traps; this image has no POSIX signals or C++ unwinding runtime. */
void abort(void){__builtin_trap();}
int __aeabi_idiv0(int value){(void)value;__builtin_trap();}
long long __aeabi_ldiv0(long long value){(void)value;__builtin_trap();}
void SysTick_Handler(void){HAL_IncTick();}
/* No C++ input in this smoke, but preserve the normal constructor contract. */
extern void (*__preinit_array_start[])(void),(*__preinit_array_end[])(void);
extern void (*__init_array_start[])(void),(*__init_array_end[])(void);
void __libc_init_array(void){
 for(void(**f)(void)=__preinit_array_start;f<__preinit_array_end;f++)(*f)();
 for(void(**f)(void)=__init_array_start;f<__init_array_end;f++)(*f)();
}
int hex_stm32_smoke_run(void){
 hex_stm32_smoke_status=0;
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK){hex_stm32_smoke_status=1;return 0;}
 context.stress_gc=1;
 HxPortConfig routes={.pin_count=256,.timeout_ms=1000};
 for(int i=0;i<HX_BUSES;i++){routes.spi[i].sck=routes.spi[i].mosi=routes.spi[i].miso=-1;routes.i2c[i].sda=routes.i2c[i].scl=-1;}
 if(hex_port_init(&routes)){hex_stm32_smoke_status=2;return 0;}
 hex_stm32_smoke_result=ha_entry(&context);
 if(context.pending_exception)hex_stm32_smoke_status=100+ha_exception_kind(&context);
 else if(context.roots||context.value_roots||context.handles||context.eh_frames)hex_stm32_smoke_status=3;
 if(hex_port_deinit())hex_stm32_smoke_status=4;
 return hex_stm32_smoke_result;
}
int main(void){HAL_Init();hex_stm32_smoke_run();for(;;)__WFI();}
