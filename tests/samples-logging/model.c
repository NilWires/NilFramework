#include "nilframework_runtime.h"
#include <stdalign.h>
uint16_t task_test_error[128];
static HaContext context;
alignas(max_align_t) static unsigned char arena[131072];
extern int32_t ha_entry(HaContext *);
void abort(void) { __builtin_trap(); }
int32_t hex_thread_sleep_ms(int32_t value) {
  (void)value;
  return -1;
}
int run_logging(void) {
  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  for (int i = 0; i < 3; i++) {
    int n = ha_entry(&context);
    if (context.pending_exception) {
      HaObject *message=ha_exception_message(&context,context.pending_exception);
      if(message){HaSequence *sequence=(HaSequence *)message;const uint16_t *chars=(const uint16_t *)(sequence+1);for(int j=0;j<sequence->length && j<127;j++)task_test_error[j]=chars[j];}
      return 10000+ha_exception_kind(&context);
    }
    if (n != 255) return n+1000;
    if(context.roots)return 20;
    if(context.value_roots)return 21;
    if(context.handles)return 22;
    int status=ha_collect(&context);if(status!=HA_OK)return 30+status;
  }
  context.statics = NULL;
  HaHeapStats stats;
  return ha_collect(&context) == HA_OK &&
                 ha_heap_stats(&context, &stats) == HA_OK &&
                 stats.objects == stats.literal_objects
             ? 0
             : 3;
}
