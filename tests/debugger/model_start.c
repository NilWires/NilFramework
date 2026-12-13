#include "nilframework_runtime.h"
#include <stdalign.h>
alignas(max_align_t) static unsigned char arena[32768];
static HaContext context;
extern int32_t ha_entry(HaContext *,int32_t,int32_t);
int32_t debug_start(void) {
    if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK) return -1;
    context.stress_gc=1;
    return ha_entry(&context,7,5);
}
/* Freestanding toolchain failure paths; never used by this valid fixture. */
void abort(void) { __builtin_trap(); }
int __aeabi_idiv0(int x) { (void)x; __builtin_trap(); }
int64_t __aeabi_ldiv0(int64_t x) { (void)x; __builtin_trap(); }
