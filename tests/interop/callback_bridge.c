#include "nilframework_callbacks.h"
#include <stdalign.h>
extern HaCallbackRegistry hex_callback_registry;
extern int hex_callback_guard_allowed;
#define REG (&hex_callback_registry)
int32_t hex_callback_wide(int32_t t,int64_t a,uint64_t b,int64_t *out) {
    const HaCallbackSignature sig={HA_CALLBACK_I64,2,{HA_CALLBACK_I64,HA_CALLBACK_U64}};
    HaCallbackValue args[2]={{.i64=a},{.u64=b}},value={0};
    int32_t status=ha_callback_invoke(REG,t,&sig,args,&value);*out=value.i64;return status;
}
#define ONE(name,ctype,member,kind) \
int32_t name(int32_t t,ctype a,ctype *out) { \
    const HaCallbackSignature sig={kind,1,{kind}}; \
    HaCallbackValue arg={.member=a},value={0}; \
    int32_t status=ha_callback_invoke(REG,t,&sig,&arg,&value);*out=value.member;return status; }
ONE(hex_callback_u32,uint32_t,u32,HA_CALLBACK_U32)
ONE(hex_callback_u64,uint64_t,u64,HA_CALLBACK_U64)
ONE(hex_callback_f32,float,f32,HA_CALLBACK_F32)
int32_t hex_callback_float(int32_t t,float a,double b,double *out) {
    const HaCallbackSignature sig={HA_CALLBACK_F64,2,{HA_CALLBACK_F32,HA_CALLBACK_F64}};
    HaCallbackValue args[2]={{.f32=a},{.f64=b}},value={0};
    int32_t status=ha_callback_invoke(REG,t,&sig,args,&value);*out=value.f64;return status;
}
int32_t hex_callback_mixed(int32_t t,int32_t a,int64_t b,float c,double d,int32_t *out) {
    const HaCallbackSignature sig={HA_CALLBACK_I32,4,{HA_CALLBACK_I32,HA_CALLBACK_I64,HA_CALLBACK_F32,HA_CALLBACK_F64}};
    HaCallbackValue args[4]={{.i32=a},{.i64=b},{.f32=c},{.f64=d}},value={0};
    int32_t status=ha_callback_invoke(REG,t,&sig,args,&value);*out=value.i32;return status;
}
int32_t hex_callback_void(int32_t t,int32_t a) {
    const HaCallbackSignature sig={HA_CALLBACK_VOID,1,{HA_CALLBACK_I32}};HaCallbackValue arg={.i32=a};
    return ha_callback_invoke(REG,t,&sig,&arg,NULL);
}
int32_t hex_callback_action(int32_t t) {
    const HaCallbackSignature sig={HA_CALLBACK_VOID,0,{0}};return ha_callback_invoke(REG,t,&sig,NULL,NULL);
}
int32_t hex_callback_buffer(int32_t token,uint8_t *data,int32_t count) {
    /* Test-only ownership check: imports receive raw numeric-array data. */
    HaSequence *owner=(HaSequence *)(data-sizeof(HaSequence));
    if(ha_sequence_length(REG->owner,owner)!=count)return 90;
    const HaCallbackSignature sig={HA_CALLBACK_I32,2,{HA_CALLBACK_I32,HA_CALLBACK_I32}};
    HaCallbackValue args[2]={{.i32=7},{.i32=5}},result={0};
    if(ha_callback_invoke(REG,token,&sig,args,&result)!=HA_CALLBACK_OK)return 91;
    if(ha_sequence_length(REG->owner,owner)!=count)return 92;
    data[0]=(uint8_t)result.i32;return data[0]+count;
}
int32_t hex_callback_live(void) {
    HaContext *c=REG->owner;HaHeapStats stats;
    if(ha_collect(c)!=HA_OK || ha_heap_stats(c,&stats)!=HA_OK)return -1;
    return (int32_t)(stats.objects-stats.literal_objects);
}
int32_t hex_callback_raise(uint8_t *data,int32_t count) {
    (void)data;(void)count;ha_exception_raise(REG->owner,HA_EX_INVALID_OPERATION);return 0;
}
#define CHECK(x) do { if(!(x))return __LINE__; } while(0)
int32_t hex_callback_contract(int32_t token) {
    HaContext *c=REG->owner;
    const HaCallbackSignature sig={HA_CALLBACK_I32,2,{HA_CALLBACK_I32,HA_CALLBACK_I32}},bad={HA_CALLBACK_U32,2,{HA_CALLBACK_I32,HA_CALLBACK_I32}};
    HaCallbackValue args[2]={{.i32=7},{.i32=5}},result={.u64=123};
    CHECK(ha_callback_invoke(REG,token,&bad,args,&result)==HA_CALLBACK_BAD_SIGNATURE && !result.u64);
    CHECK(ha_callback_invoke(REG,token,&sig,NULL,&result)==HA_CALLBACK_BAD_ARGUMENT);
    CHECK(ha_callback_invoke(REG,token,&sig,args,NULL)==HA_CALLBACK_BAD_ARGUMENT);
    CHECK(ha_callbacks_unbind(c,REG)==HA_CALLBACK_BUSY);
    hex_callback_guard_allowed=0;
    int status=ha_callback_invoke(REG,token,&sig,args,&result);
    hex_callback_guard_allowed=1;
    CHECK(status==HA_CALLBACK_WRONG_CONTEXT);
    c->collecting=1;status=ha_callback_invoke(REG,token,&sig,args,&result);c->collecting=0;
    CHECK(status==HA_CALLBACK_WRONG_CONTEXT);
    ha_exception_raise(c,HA_EX_INVALID_OPERATION);HaObject *pending=ha_exception_pending(c);
    CHECK(ha_callback_invoke(REG,token,&sig,args,&result)==HA_CALLBACK_PENDING_EXCEPTION && ha_exception_pending(c)==pending);
    ha_exception_clear(c);
    HaCallbackRegistry unbound={0};CHECK(ha_callback_invoke(&unbound,token,&sig,args,&result)==HA_CALLBACK_NOT_BOUND);
    CHECK(ha_callback_invoke(REG,token,&sig,args,args)==HA_CALLBACK_OK && args[0].i32==19); // alias-safe copied args
    static HaContext other_context;
    static HaCallbackRegistry other;
    alignas(max_align_t) static unsigned char arena[1024];
    CHECK(ha_context_init(&other_context,arena,sizeof(arena))==HA_OK);
    CHECK(ha_callbacks_bind(&other_context,&other,REG->guard,REG->guard_state)==HA_CALLBACK_OK);
    CHECK(ha_callback_invoke(&other,token,&sig,args,&result)==HA_CALLBACK_INVALID_TOKEN);
    CHECK(ha_callback_unregister(&other_context,token)==HA_CALLBACK_INVALID_TOKEN);
    CHECK(ha_callbacks_unbind(&other_context,&other)==HA_CALLBACK_OK);
    return 0;
}
