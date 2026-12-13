#include "../analog/board.c"
#define vTaskDelay fixture_vTaskDelay
#include "../ports/sdk_model.c"
#undef vTaskDelay
#include "nilframework_runtime.h"
#include <stdalign.h>
extern void slave_model_tick(void);
extern int slave_model_active(void);
#if defined(MODEL_SLAVE_SAMPLE)
extern void ha_entry(HaContext*);
#else
extern int32_t ha_entry(HaContext*);
#endif
static HaContext context;
alignas(max_align_t) static uint8_t arena[65536];
void vTaskDelay(uint32_t ticks){fixture_vTaskDelay(ticks);slave_model_tick();}
void abort(void){__builtin_trap();}
#if defined(MODEL_SLAVE_SAMPLE)
volatile int slave_sample_finished,slave_sample_exception;
extern void slave_model_peer_start(void);
void run_slave_sample(void){
 if(model_board_init()<0 || ha_context_init(&context,arena,sizeof(arena))!=HA_OK){slave_sample_finished=-1;return;}
 context.stress_gc=1;slave_model_peer_start();ha_entry(&context);
 slave_sample_exception=context.pending_exception?ha_exception_kind(&context):0;slave_sample_finished=1;
}
#else
int run_slave(void){
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=1;size_t baseline=0;
 for(int i=0;i<3;i++){
  if(model_board_init()<0)return 2;int result=ha_entry(&context);
  if(context.pending_exception)return 100+ha_exception_kind(&context);if(result!=255)return 1000+result;
  if(model_board_finish()<0 || slave_model_active() || model_units())return 3;
  if(context.roots || context.value_roots || context.handles || context.eh_frames)return 4;
  HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 5;
  if(i && stats.allocated_payload_bytes!=baseline)return 6;baseline=stats.allocated_payload_bytes;
 }
 context.statics=NULL;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 7;return 0;
}
#endif
