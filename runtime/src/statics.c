#include "runtime_internal.h"
HaStatic *ha_static_get(HaContext *c, const HaType *type)
{
    if (!c || !c->first) return NULL;
    for (HaStatic *s = c->statics; s; s = s->next) if (s->header.type == type) return s;
    HaStatic *s = (HaStatic *)ha_alloc(c,type);
    if (!s) { ha_exception_raise(c,HA_EX_OOM); return NULL; }
    s->next = c->statics; c->statics = s;
    return s;
}
int32_t ha_static_state(HaContext *c, HaStatic *s)
{
    if (!s->state) { s->state = 1; return 0; }
    if (s->state == 3) { ha_exception_restore(c,s->error); ha_debug_exception(c,s->error,1); }
    return s->state;
}
void ha_static_complete(HaContext *c, HaStatic *s)
{
    if (ha_exception_pending(c)) {
        HaObject *inner = ha_exception_pending(c);
        HaObject *wrapper = ha_exception_new(c,HA_EX_TYPE_INITIALIZATION,NULL,inner);
        if (wrapper) ha_exception_restore(c,wrapper);
        s->error = ha_exception_pending(c); s->state = 3;
        ha_debug_exception(c,s->error,1);
    } else s->state = 2;
}
