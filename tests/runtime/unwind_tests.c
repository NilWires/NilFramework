#include "nilframework_runtime.h"
#include <stdalign.h>
#define CHECK(x) do { if (!(x)) return __LINE__; } while (0)
static int trace;
static int32_t rejected_filter(HaContext *c,void *environment,HaObject *exception)
{
    (void)environment; (void)exception; trace++;
    ha_exception_raise(c,HA_EX_ARGUMENT); return 1;
}
static int32_t inner_search(HaContext *c,void *environment,int32_t ip)
{
    (void)environment; (void)ip;
    return ha_filter_invoke(c,rejected_filter,NULL) ? 1 : 0;
}
static int32_t outer_search(HaContext *c,void *environment,int32_t ip)
{
    (void)environment; (void)ip; trace+=10;
    return ha_exception_matches(c,HA_EX_INVALID_OPERATION) ? 3 : 0;
}
int run_unwind_tests(void)
{
    alignas(max_align_t) unsigned char arena[2048]; HaContext c;
    HaRootFrame outer={0},inner={0}; HaEhFrame outer_eh={0},inner_eh={0};
    HaObject *saved=NULL; HaEhState state;
    CHECK(ha_context_init(&c,arena,sizeof(arena))==HA_OK); c.stress_gc=1; trace=0;
    CHECK(ha_roots_push(&c,&outer,&saved,1)==HA_OK);
    CHECK(ha_eh_push(&c,&outer_eh,&outer,outer_search,NULL)==HA_OK);
    CHECK(ha_roots_push(&c,&inner,NULL,0)==HA_OK);
    CHECK(ha_eh_push(&c,&inner_eh,&inner,inner_search,NULL)==HA_OK);
    ha_exception_raise(&c,HA_EX_INVALID_OPERATION); ha_eh_search(&c);
    CHECK(trace==11 && ha_exception_kind(&c)==HA_EX_INVALID_OPERATION);
    CHECK(ha_eh_selected(&c,&outer_eh)==3 && !ha_eh_selected(&c,&inner_eh));
    ha_eh_search(&c); CHECK(trace==11);
    saved=ha_eh_suspend(&c,&state); CHECK(!ha_exception_pending(&c));
    ha_exception_raise(&c,HA_EX_ARGUMENT); ha_exception_clear(&c);
    CHECK(ha_collect(&c)==HA_OK);
    ha_eh_resume(&c,&state); CHECK(ha_exception_pending(&c)==saved && ha_eh_selected(&c,&outer_eh)==3);
    CHECK(ha_roots_pop(&c,&inner)==HA_OK && c.eh_frames==&outer_eh);
    saved=ha_exception_take(&c); CHECK(!c.eh_target && !c.eh_searched);
    saved=NULL;
    CHECK(ha_roots_pop(&c,&outer)==HA_OK && !c.eh_frames && !c.eh_stop);
    CHECK(ha_collect(&c)==HA_OK);
    return 0;
}
