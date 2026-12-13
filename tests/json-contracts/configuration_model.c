#define run_files unused_run_files
#include "../files/model.c"
#undef run_files
static HaContext json_context;alignas(max_align_t)static uint8_t json_arena[196608];
int run_json_configuration(void){
 if(!initialized){if(hex_files_init(1,&ops))return 1;initialized=1;}
 if(ha_context_init(&json_context,json_arena,sizeof(json_arena))!=HA_OK)return 2;json_context.stress_gc=1;
 for(int i=0;i<3;i++){
  int result=ha_entry(&json_context);if(result!=255 || json_context.pending_exception)return 1000+result;
  for(int j=0;j<8;j++)if(handles[j].used || files[j].path[0])return 3;
  if(json_context.roots || json_context.value_roots || json_context.handles || json_context.eh_frames || ha_collect(&json_context)!=HA_OK)return 4;
 }
 json_context.statics=NULL;HaHeapStats stats;
 return ha_collect(&json_context)==HA_OK && ha_heap_stats(&json_context,&stats)==HA_OK && stats.objects==stats.literal_objects?0:5;
}
