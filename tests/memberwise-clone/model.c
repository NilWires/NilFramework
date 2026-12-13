#include "nilframework_runtime.h"
#include "nilframework_object_clone.h"
#include <stdalign.h>
static HaContext context;
alignas(max_align_t) static unsigned char arena[65536];
extern int32_t ha_entry(HaContext *);
void abort(void) { __builtin_trap(); }
int32_t hex_thread_sleep_ms(int32_t value) {
  (void)value;
  return -1;
}
static int native_sequences(void){
 static const HaType ints={HA_RUNTIME_ABI,sizeof(HaSequence),0,NULL,HA_TYPE_VALUE_ARRAY,4,NULL};
 static const HaType refs={HA_RUNTIME_ABI,sizeof(HaSequence),0,NULL,HA_TYPE_REFERENCE_ARRAY,sizeof(HaObject*),NULL};
 static const uint16_t text[]={0x1234,0xd83d,0xde42};
 HaObject *roots[6]={0};HaRootFrame frame={0};if(ha_roots_push(&context,&frame,roots,6)!=HA_OK)return 20;
 roots[0]=(HaObject*)ha_array_new(&context,&ints,2);if(!roots[0])return 21;((int32_t*)((HaSequence*)roots[0]+1))[0]=37;
 roots[1]=hex_object_clone(&context,roots[0]);if(!roots[1] || roots[0]==roots[1] || ((int32_t*)((HaSequence*)roots[1]+1))[0]!=37)return 22;
 roots[2]=(HaObject*)ha_string_literal(&context,text,3);roots[3]=hex_object_clone(&context,roots[2]);if(!roots[3] || roots[2]==roots[3] || ((HaSequence*)roots[3])->flags || ((uint16_t*)((HaSequence*)roots[3]+1))[2]!=0xde42)return 23;
 roots[4]=(HaObject*)ha_array_new(&context,&refs,1);((HaObject**)((HaSequence*)roots[4]+1))[0]=roots[2];roots[5]=hex_object_clone(&context,roots[4]);if(!roots[5] || ((HaObject**)((HaSequence*)roots[5]+1))[0]!=roots[2])return 24;
 roots[4]=(HaObject*)ha_string_literal(&context,NULL,0);roots[5]=hex_object_clone(&context,roots[4]);if(!roots[5] || roots[4]==roots[5] || ((HaSequence*)roots[5])->length || ((HaSequence*)roots[5])->flags)return 25;
 if(ha_collect(&context)!=HA_OK || ha_roots_pop(&context,&frame)!=HA_OK)return 26;return 0;
}
int run_clone(void) {
  if (ha_context_init(&context, arena, sizeof(arena)) != HA_OK)
    return 1;
  context.stress_gc = 1;
  int native_result=native_sequences();if(native_result)return native_result;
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
