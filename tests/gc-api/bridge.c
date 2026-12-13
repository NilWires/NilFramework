#include "nilframework_runtime.h"
#include "nilframework_callbacks.h"
#include <stdalign.h>
_Static_assert(sizeof(HaHeapStats)==9*sizeof(size_t),"ABI-5 heap statistics layout");
_Static_assert(offsetof(HaHeapStats,free_payload_bytes)==3*sizeof(size_t),"ABI-5 free memory field");
alignas(max_align_t) static unsigned char arena[32768];
static HaContext context;
static HaCallbackRegistry callbacks;
static int allow(HaContext *owner,void *state){(void)state;return owner==&context;}
extern int32_t ha_entry(HaContext *);
int32_t hex_test_gc_used(void){HaHeapStats s;return ha_heap_stats(&context,&s)==HA_OK?(int32_t)s.allocated_payload_bytes:-1;}
int32_t hex_test_gc_count(void){HaHeapStats s;return ha_heap_stats(&context,&s)==HA_OK?(int32_t)s.collections:-1;}
uint32_t hex_test_gc_free(void){HaHeapStats s;return ha_heap_stats(&context,&s)==HA_OK?(uint32_t)s.free_payload_bytes:0;}
int32_t hex_test_gc_callback(int32_t token,int32_t value)
{
 const HaCallbackSignature signature={HA_CALLBACK_I32,1,{HA_CALLBACK_I32}};
 const HaCallbackValue arguments[1]={{.i32=value}};HaCallbackValue result;
 return ha_callback_invoke(&callbacks,token,&signature,arguments,&result)==HA_CALLBACK_OK?result.i32:-1;
}
int32_t run_gc(void)
{
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;
 if(ha_callbacks_bind(&context,&callbacks,allow,NULL)!=HA_CALLBACK_OK)return 5;
 if(ha_entry(&context)!=255 || ha_exception_pending(&context))return 2;
 if(context.roots || context.value_roots)return 3;
 if(ha_callbacks_unbind(&context,&callbacks)!=HA_CALLBACK_OK)return 6;
 return ha_collect(&context)==HA_OK?0:4;
}
void abort(void){__builtin_trap();}
int __aeabi_idiv0(int value){(void)value;__builtin_trap();}
int64_t __aeabi_ldiv0(int64_t value){(void)value;__builtin_trap();}
