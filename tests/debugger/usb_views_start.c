#include "nilframework_runtime.h"
#include <stdalign.h>
alignas(max_align_t) static unsigned char arena[32768];
static HaContext context;
extern int32_t ha_entry(HaContext *);
volatile int32_t usb_views_result;
int32_t debug_start(void)
{
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return -1;
    context.stress_gc=1;
    for(;;)usb_views_result=ha_entry(&context);
}
void abort(void) { __builtin_trap(); }
int __aeabi_idiv0(int value) { (void)value; __builtin_trap(); }
int64_t __aeabi_ldiv0(int64_t value) { (void)value; __builtin_trap(); }
