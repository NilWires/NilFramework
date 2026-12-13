#include "nilframework_runtime.h"
#include <stdalign.h>
static HaContext context;
alignas(max_align_t) static uint8_t arena[196608];
extern int32_t ha_entry(HaContext *);
void abort(void){__builtin_trap();}
int run_text_reader(void){
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;
 context.stress_gc=1;
 for(int i=0;i<3;i++){
  int result=ha_entry(&context);if(result!=255 || context.pending_exception)return 1000+result;
  if(context.roots || context.value_roots || context.handles || context.eh_frames)return 2;
  if(ha_collect(&context)!=HA_OK)return 3;
 }
 context.statics=NULL;HaHeapStats stats;
 return ha_collect(&context)==HA_OK && ha_heap_stats(&context,&stats)==HA_OK && stats.objects==stats.literal_objects?0:4;
}
