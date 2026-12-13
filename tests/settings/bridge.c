#include "nilframework_runtime.h"
#include "nilframework_settings.h"

#include <stdalign.h>
extern int model_settings_init(void), model_settings_resources(void);

extern int32_t ha_entry(HaContext *);
#ifndef HA_SETTINGS_HEAP_BYTES
#define HA_SETTINGS_HEAP_BYTES 65536
#endif
static alignas(max_align_t) uint8_t arena[HA_SETTINGS_HEAP_BYTES];
static HaContext context;
static int checkpoint;
void model_mark(int n) { checkpoint = n; }
uint16_t task_test_error[128];
void model_collect(void) {
  if (ha_collect(&context) != HA_OK)
    __builtin_trap();
}
int run_settings(void) {

  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  size_t baseline = 0;
  for (int i = 0; i < 3; i++) {
    if (model_settings_init() < 0)
      return 2;
    int result = ha_entry(&context);
    if (context.pending_exception) {
      HaSequence *text = (HaSequence *)ha_exception_message(
          &context, context.pending_exception);
      for (int j = 0; text && j < text->length && j < 127; j++)
        task_test_error[j] = ((uint16_t *)(text + 1))[j];
      return 100 + checkpoint;
    }
    if (result != 255)
      return 1000 + result;
    if (model_settings_resources() != 0)
      return 3;
    if (context.roots || context.value_roots || context.handles ||
        context.eh_frames)
      return 4;
    HaHeapStats stats;
    if (ha_collect(&context) != HA_OK ||
        ha_heap_stats(&context, &stats) != HA_OK)
      return 5;
    if (i && stats.allocated_payload_bytes != baseline)
      return 6;
    baseline = stats.allocated_payload_bytes;
  }
  context.statics = NULL;
  HaHeapStats stats;
  if (ha_collect(&context) != HA_OK ||
      ha_heap_stats(&context, &stats) != HA_OK ||
      stats.objects != stats.literal_objects)
    return 7;
  return 0;
}
void abort(void) { __builtin_trap(); }
