#include "nilframework_runtime.h"
#include <stdalign.h>
static HaContext context;
alignas(max_align_t) static unsigned char arena[131072];
extern int32_t ha_entry(HaContext *);
void abort(void) { __builtin_trap(); }
int32_t hex_thread_sleep_ms(int32_t value) {
  (void)value;
  return -1;
}
int run_attributes(void) {
  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  for (int i = 0; i < 3; i++) {
    int n = ha_entry(&context);
    if (n != 255 || context.pending_exception)
      return n + 1000;
    if (context.roots || context.value_roots || context.handles ||
        ha_collect(&context) != HA_OK)
      return 2;
  }
  context.statics = NULL;
  HaHeapStats stats;
  return ha_collect(&context) == HA_OK &&
                 ha_heap_stats(&context, &stats) == HA_OK &&
                 stats.objects == stats.literal_objects
             ? 0
             : 3;
}
