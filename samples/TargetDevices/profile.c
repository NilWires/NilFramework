#include "nilframework_port_async_managed.h"
#include <stdalign.h>
#ifndef HEX_TARGET_HEAP_BYTES
#define HEX_TARGET_HEAP_BYTES 16384
#endif
static alignas(max_align_t) unsigned char arena[HEX_TARGET_HEAP_BYTES];
HaContext hex_target_context;
volatile int hex_demo_enable, hex_demo_result;
volatile unsigned hex_demo_heap_peak, hex_demo_allocations;
extern int ha_entry(HaContext *, int);
void hex_demo_checkpoint(int phase) {
  (void)phase;
  HaHeapStats s;
  if (ha_heap_stats(&hex_target_context, &s) == HA_OK) {
    unsigned used = (unsigned)(s.arena_bytes - s.free_payload_bytes);
    if (used > hex_demo_heap_peak)
      hex_demo_heap_peak = used;
    hex_demo_allocations = (unsigned)s.allocations;
  }
}
int hex_target_run(void) {
  if (ha_context_init(&hex_target_context, arena, sizeof(arena)) != HA_OK)
    return -1;
  if (hex_port_async_bind(&hex_target_context))
    return -2;
  int result = ha_entry(&hex_target_context, 0);
  hex_demo_checkpoint(9);
  if (hex_target_context.pending_exception)
    return -3;
  if (hex_port_async_unbind())
    return -4;
  if (hex_port_deinit())
    return -5;
  return result;
}
