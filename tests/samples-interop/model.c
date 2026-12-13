#include "nilframework_runtime.h"
#include <stdalign.h>
static int serial_reads, calculations, errors;
void hex_sample_serial(uint8_t *data) {
  serial_reads++;
  if (!data) {
    errors++;
    return;
  }
  for (int i = 0; i < 12; i++)
    data[i] = (uint8_t)(0xA0 + i);
}
double hex_sample_calculate(double value) {
  calculations++;
  if (value != 11.12 && value != -2.5)
    errors++;
  return value * value + 42.0;
}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms>=0)errors++;return -1;}
void abort(void) { __builtin_trap(); }
extern int32_t ha_entry(HaContext *);
static HaContext context;
alignas(max_align_t) static uint8_t arena[65536];
int run_interop_sample(void) {
  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  serial_reads = calculations = errors = 0;
  for (int i = 0; i < 3; i++) {
    if (ha_entry(&context) != 255 || context.pending_exception)
      return 2;
    if (context.roots || context.value_roots || context.handles ||
        ha_collect(&context) != HA_OK)
      return 3;
  }
  if (serial_reads != 1 || calculations != 6 || errors)
    return 4;
  context.statics = NULL;
  HaHeapStats stats;
  return ha_collect(&context) == HA_OK &&
                 ha_heap_stats(&context, &stats) == HA_OK &&
                 stats.objects == stats.literal_objects
             ? 0
             : 5;
}
