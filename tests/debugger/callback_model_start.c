#include "nilframework_callbacks.h"
#include <stdalign.h>
alignas(max_align_t) static unsigned char arena[32768];
static HaContext context;
HaCallbackRegistry hex_callback_registry;
extern int32_t ha_entry(HaContext *);
volatile int32_t callback_model_result;
static int allowed(HaContext *c,void *state) { (void)c;(void)state;return 1; }
int32_t debug_start(void)
{
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return -1;
    context.stress_gc=1;
    if(ha_callbacks_bind(&context,&hex_callback_registry,allowed,NULL)!=HA_CALLBACK_OK)return -2;
    for(;;)callback_model_result=ha_entry(&context);
}
void abort(void) { __builtin_trap(); }
int __aeabi_idiv0(int x) { (void)x; __builtin_trap(); }
int64_t __aeabi_ldiv0(int64_t x) { (void)x; __builtin_trap(); }
