#include "nilframework_port_async_managed.h"
#include "nilframework_runtime.h"
#include "nilframework_callbacks.h"
#include <stdalign.h>
extern void model_loopback(int),model_advance_ms(unsigned),model_step(void),model_gpio_raise(int,int);
extern int hex_board_init(void),hex_board_deinit(void),run_fixture_contracts(void);
extern int32_t ha_entry(HaContext *);
extern int analog_model_units(void),uart_model_units(void);
static alignas(max_align_t) uint8_t arena[16384];
static HaContext context;
HaCallbackRegistry hex_callback_registry;
static int owner(HaContext *c,void *state){(void)state;return c==&context;}
void hex_fixture_collect(void){if(ha_collect(&context))__builtin_trap();}
void model_tick(unsigned n){model_advance_ms(n);}
void model_edge(int value){model_gpio_raise(3,value);}
void model_progress(void){model_step();}
extern int64_t model_raw_time(void);
/* Deterministic RTOS-double progress; real SDK workers run independently. */
int64_t esp_timer_get_time(void){model_step();return model_raw_time();}
int run_esp_fixture(void){
 int e=run_fixture_contracts();if(e)return 10000+e;
 if(hex_board_init() || ha_context_init(&context,arena,sizeof(arena)))return 1;
 context.stress_gc=1;model_loopback(1);
 if(ha_callbacks_bind(&context,&hex_callback_registry,owner,NULL) || hex_port_async_bind(&context))return 2;
 int result=ha_entry(&context);if(context.pending_exception)return 100+ha_exception_kind(&context);if(result!=255)return 1000+result;
 if(context.roots || context.value_roots || context.handles || context.eh_frames)return 3;
 if(hex_port_async_unbind() || ha_callbacks_unbind(&context,&hex_callback_registry) || hex_board_deinit())return 4;
 if(analog_model_units() || uart_model_units())return 6;
 context.statics=NULL;HaHeapStats stats;if(ha_collect(&context) || ha_heap_stats(&context,&stats) || stats.objects!=stats.literal_objects)return 5;return 0;
}
void abort(void){__builtin_trap();}
