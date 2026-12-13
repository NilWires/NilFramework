#include "nilframework_stacktrace.h"
#include <stdalign.h>
static HaContext context;
alignas(max_align_t) static unsigned char arena[4096];
static const HaType owner_type = {
    HA_RUNTIME_ABI, sizeof(HaObject), 0, NULL, HA_TYPE_FIXED, 0, NULL};
int32_t model_weak_oom(void) {
  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  HaObject *owner = ha_alloc(&context, &owner_type);
  HaRootFrame frame = {0};
  if (!owner || ha_roots_push(&context, &frame, &owner, 1) != HA_OK)
    return 2;
  HaHeapStats stats;
  if (ha_heap_stats(&context, &stats) != HA_OK)
    return 3;
  HaType pressure_type = {HA_RUNTIME_ABI,
                          (uint32_t)stats.largest_free_payload_bytes,
                          0,
                          NULL,
                          HA_TYPE_FIXED,
                          0,
                          NULL};
  HaObject *pressure = ha_alloc(&context, &pressure_type);
  HaHandle hold = {0};
  if (!pressure || ha_handle_acquire(&context, &hold, pressure) != HA_OK)
    return 4;
  hex_weak_bind(&context, owner, owner);
  if (context.pending_exception != &context.emergency_oom.header)
    return 5;
  ha_exception_clear(&context);
  if (ha_handle_release(&context, &hold) != HA_OK ||
      ha_collect(&context) != HA_OK)
    return 6;
  hex_weak_bind(&context, owner, &context.emergency_oom.header);
  if (context.pending_exception || ha_collect(&context) != HA_OK ||
      hex_weak_read(&context, owner) != &context.emergency_oom.header)
    return 7;
  hex_weak_bind(&context, owner, (HaObject *)&context.oom_message);
  if (ha_collect(&context) != HA_OK ||
      hex_weak_read(&context, owner) != (HaObject *)&context.oom_message)
    return 8;
  ha_roots_pop(&context, &frame);
  return ha_collect(&context) == HA_OK && !context.handles ? 255 : 9;
}
