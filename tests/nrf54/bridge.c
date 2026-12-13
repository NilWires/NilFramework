#include "nilframework_analog.h"
#include "nilframework_nrf54.h"
#include "nilframework_runtime.h"
#include "nilframework_uart.h"
#include "sdk.h"
#include <stdalign.h>
extern int nilframework_nrf_board_init(void), run_contracts(void);
extern int32_t ha_entry(HaContext *);
static alignas(max_align_t) uint8_t arena[65536];
static HaContext context;
int run_nrf(void) {
  int e = run_contracts();
  if (e)
    return 10000 + e;
  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  size_t baseline = 0;
  for (int i = 0; i < 20; i++) {
    if (nilframework_nrf_board_init())
      return 2;
    int result = ha_entry(&context);
    if (ha_exception_pending(&context))
      return 100 + ha_exception_kind(&context);
    if (result != 255)
      return 1000 + result;
    if (hex_analog_deinit() || hex_uart_deinit() || hex_port_deinit())
      return 3;
    if (context.roots || context.value_roots || context.handles ||
        context.eh_frames)
      return 4;
    HaHeapStats stats;
    if (ha_collect(&context) != HA_OK ||
        ha_heap_stats(&context, &stats) != HA_OK)
      return 5;
    if (i && baseline != stats.allocated_payload_bytes)
      return 6;
    baseline = stats.allocated_payload_bytes;
  }
  context.statics = NULL;
  HaHeapStats stats;
  return ha_collect(&context) != HA_OK ||
                 ha_heap_stats(&context, &stats) != HA_OK ||
                 stats.objects != stats.literal_objects
             ? 7
             : 0;
}
void abort(void) { __builtin_trap(); }
