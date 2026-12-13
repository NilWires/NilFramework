#include "nilframework_runtime.h"
#include <stdalign.h>
#define CHECK(x) do { if (!(x)) return __LINE__; } while (0)
typedef struct Value { HaObject *node; int32_t number; } Value;
typedef struct Box { HaObject header; Value value; } Box;
static const uint32_t refs[]={offsetof(Value,node)},box_refs[]={offsetof(Box,value.node)};
static const HaType value_type={HA_RUNTIME_ABI,sizeof(Value),1,refs,HA_TYPE_VALUE,0,NULL};
static const HaType box_type={HA_RUNTIME_ABI,sizeof(Box),1,box_refs,HA_TYPE_BOX,0,&value_type};
static const HaType array_type={HA_RUNTIME_ABI,sizeof(HaSequence),1,refs,HA_TYPE_STRUCT_ARRAY,sizeof(Value),NULL};
static const HaType leaf_type={HA_RUNTIME_ABI,sizeof(HaObject),0,NULL,HA_TYPE_FIXED,0,NULL};
int run_value_tests(void)
{
    alignas(max_align_t) unsigned char arena[2048]; HaContext c; HaRootFrame frame={0}; HaObject *roots[2]={0}; HaHeapStats stats;
    CHECK(ha_context_init(&c,arena,sizeof(arena))==HA_OK); c.stress_gc=1;
    CHECK(ha_roots_push(&c,&frame,roots,2)==HA_OK);
    HaSequence *array=ha_array_new(&c,&array_type,2); CHECK(array); roots[0]=&array->header;
    Value *first=ha_array_at(&c,array,0,sizeof(Value),0); CHECK(first);
    first->node=ha_alloc(&c,&leaf_type); CHECK(first->node); first->number=73;
    Box *box=(Box *)ha_alloc(&c,&box_type); CHECK(box); roots[1]=&box->header; box->value=*first;
    first->node=NULL; roots[0]=NULL;
    CHECK(ha_collect(&c)==HA_OK);
    CHECK(ha_heap_stats(&c,&stats)==HA_OK && stats.objects==2);
    Value *value=ha_unbox(&c,&box->header,&value_type); CHECK(value && value->number==73 && value->node);
    CHECK(!ha_unbox(&c,&box->header,&leaf_type) && ha_exception_kind(&c)==HA_EX_INVALID_CAST); ha_exception_clear(&c);
    CHECK(!ha_unbox(&c,NULL,&value_type) && ha_exception_kind(&c)==HA_EX_NULL_REFERENCE); ha_exception_clear(&c);
    roots[1]=NULL; CHECK(ha_collect(&c)==HA_OK);
    CHECK(ha_heap_stats(&c,&stats)==HA_OK && stats.objects==0);
    CHECK(ha_roots_pop(&c,&frame)==HA_OK);
    return 0;
}
