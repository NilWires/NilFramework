#include "analog_sdk.h"
#include "nilframework_analog.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
extern int model_board_init(void), model_board_finish(void);

extern int32_t ha_entry(HaContext *);
#ifndef HA_ANALOG_HEAP_BYTES
#define HA_ANALOG_HEAP_BYTES 65536
#endif
static alignas(max_align_t) uint8_t arena[HA_ANALOG_HEAP_BYTES];
static HaContext context;
void model_collect(void) {
  if (ha_collect(&context) != HA_OK)
    __builtin_trap();
}
static int run_inner(void) {

  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  size_t baseline = 0;
  for (int i = 0; i < 3; i++) {
    if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)return 1;
    context.stress_gc=1;
    if (model_board_init() < 0)
      return 2;
    int result = ha_entry(&context);
    if (context.pending_exception)
      return 100 + ha_exception_kind(&context);
    if (result != 255)
      return 1000 + result;
    if (model_board_finish() < 0 || model_units())
      return 3;
    /* A presentation session owns dispatcher weak-reference bookkeeping.
     * Drop session statics and collect before requiring all native handles gone. */
    context.statics = NULL;
    if (ha_collect(&context) != HA_OK)return 8;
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

uint16_t task_test_error[128];
int run_shiftregister(void){int result=run_inner();if(context.pending_exception){HaSequence *message=(HaSequence *)ha_exception_message(&context,context.pending_exception);int n=message?ha_sequence_length(&context,message):0;if(n>127)n=127;for(int i=0;i<n;i++)task_test_error[i]=(uint16_t)ha_string_char(&context,message,i);task_test_error[n]=0;}return result;}
