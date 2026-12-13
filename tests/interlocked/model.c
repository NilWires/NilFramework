#include "nilframework_runtime.h"
#include <stdalign.h>
alignas(max_align_t) static unsigned char arena[32768];
static HaContext context;
extern int32_t ha_entry(HaContext *);
void abort(void) { __builtin_trap(); }
int run_atomics(void) {
  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  for (int i = 0; i < 10; i++) {
    if (ha_entry(&context) != 255 || context.pending_exception ||
        context.roots || context.value_roots || context.handles)
      return 2;
    if (ha_collect(&context) != HA_OK)
      return 3;
  }
  context.statics = NULL;
  HaHeapStats stats;
  return ha_collect(&context) == HA_OK &&
                 ha_heap_stats(&context, &stats) == HA_OK &&
                 stats.objects == stats.literal_objects
             ? 0
             : 4;
}
