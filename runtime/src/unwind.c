#include "runtime_internal.h"

HaStatus ha_eh_push(HaContext *c, HaEhFrame *frame, HaRootFrame *owner, HaEhSearch search, void *environment)
{
    if (!c || !c->first || !frame || frame->owner || owner != c->roots || !owner || !search) return HA_BAD_ARGUMENT;
    frame->previous=c->eh_frames; frame->owner=owner; frame->search=search; frame->environment=environment; frame->ip=-1;
    c->eh_frames=frame; return HA_OK;
}
void ha_eh_search(HaContext *c)
{
    if (!c || !c->pending_exception || c->eh_searched) return;
    c->eh_target=NULL; c->eh_handler=0;
    for (HaEhFrame *frame=c->eh_frames; frame && frame!=c->eh_stop; frame=frame->previous) {
        int32_t handler=frame->search(c,frame->environment,frame->ip);
        if (handler>0) { c->eh_target=frame; c->eh_handler=handler; break; }
    }
    c->eh_searched=1;
}
int32_t ha_eh_selected(HaContext *c, HaEhFrame *frame) { return c && c->eh_target==frame ? c->eh_handler : 0; }
HaObject *ha_eh_suspend(HaContext *c, HaEhState *state)
{
    state->exception=c->pending_exception; state->target=c->eh_target; state->handler=c->eh_handler; state->searched=c->eh_searched;
    ha_exception_clear(c); return state->exception;
}
void ha_eh_resume(HaContext *c, const HaEhState *state)
{
    c->pending_exception=state->exception; c->eh_target=state->target; c->eh_handler=state->handler; c->eh_searched=state->searched;
}
void ha_eh_boundary_enter(HaContext *c, HaEhBoundary *boundary) { boundary->previous=c->eh_stop; c->eh_stop=c->eh_frames; }
void ha_eh_boundary_leave(HaContext *c, const HaEhBoundary *boundary) { c->eh_stop=boundary->previous; }
int32_t ha_filter_invoke(HaContext *c, HaFilter filter, void *environment)
{
    HaObject *exception=c->pending_exception;
    HaRootFrame roots={0};
    if (ha_roots_push(c,&roots,&exception,1)!=HA_OK) return 0;
    HaEhState state; HaEhBoundary boundary;
    ha_eh_suspend(c,&state); ha_eh_boundary_enter(c,&boundary);
    int32_t accepted=filter(c,environment,exception);
    if (c->pending_exception) accepted=0;
    ha_eh_boundary_leave(c,&boundary); ha_eh_resume(c,&state);
    ha_roots_pop(c,&roots);
    return accepted!=0;
}
