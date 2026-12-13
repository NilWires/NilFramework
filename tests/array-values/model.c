#include "nilframework_runtime.h"
#include <stdalign.h>
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[131072];
uint16_t task_test_error[128];void abort(void){__builtin_trap();}
static HaHandle pressure_handles[128];static HaType pressure_types[128];static unsigned pressure_count;
#ifndef ARRAY_EXPECTED
#define ARRAY_EXPECTED 255
#endif
void array_pressure(void){if(pressure_count || ha_collect(&context)!=HA_OK)__builtin_trap();for(unsigned i=0;i<128;i++){HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)__builtin_trap();size_t bytes=stats.largest_free_payload_bytes;if(bytes<sizeof(HaObject))return;pressure_types[i]=(HaType){HA_RUNTIME_ABI,(uint32_t)bytes,0,0,HA_TYPE_FIXED,0,0};HaObject *o=ha_alloc(&context,&pressure_types[i]);if(!o || ha_handle_acquire(&context,&pressure_handles[i],o)!=HA_OK)__builtin_trap();pressure_count++;}__builtin_trap();}
void array_unpressure(void){while(pressure_count)if(ha_handle_release(&context,&pressure_handles[--pressure_count])!=HA_OK)__builtin_trap();if(ha_collect(&context)!=HA_OK)__builtin_trap();}
int run_array_values(void){if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=1;size_t baseline=0;for(int i=0;i<3;i++){int n=ha_entry(&context);if(context.pending_exception){HaSequence *m=(HaSequence*)ha_exception_message(&context,context.pending_exception);for(int c=0;m && c<m->length && c<127;c++)task_test_error[c]=((uint16_t*)(m+1))[c];return 10000+ha_exception_kind(&context);}if(n!=ARRAY_EXPECTED)return 1000+(n&255);if(pressure_count || context.roots || context.value_roots || context.handles || context.eh_frames)return 2;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 3;if(i && baseline!=stats.allocated_payload_bytes)return 4;baseline=stats.allocated_payload_bytes;}context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 5;return 0;}
