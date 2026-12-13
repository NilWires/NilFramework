#include "nilframework_callbacks.h"
#include <limits.h>
static HaCallbackRegistry *registries[HA_CALLBACK_CONTEXTS];
static uint32_t next_token=1; /* Never wrap or reuse a published token. */
static HaCallbackRegistry *find(HaContext *c) {
    for(unsigned i=0;i<HA_CALLBACK_CONTEXTS;i++)if(registries[i] && registries[i]->owner==c)return registries[i];
    return NULL;
}
static int bound(HaCallbackRegistry *r) {
    for(unsigned i=0;i<HA_CALLBACK_CONTEXTS;i++)if(r && registries[i]==r)return 1;
    return 0;
}
/* Shared only with the optional marshalling module. */
HaCallbackRegistry *ha_callback_registry_internal(HaContext *c) {return find(c);}
HaCallbackStatus ha_callback_check_internal(HaCallbackRegistry *r) {
    if(!bound(r))return HA_CALLBACK_NOT_BOUND;
    return !r->guard(r->owner,r->guard_state) || r->owner->collecting ? HA_CALLBACK_WRONG_CONTEXT : HA_CALLBACK_OK;
}
static HaCallbackSlot *slot(HaCallbackRegistry *r,int32_t token) {
    if(r && token>0)for(unsigned i=0;i<HA_CALLBACK_CAPACITY;i++)if(r->slots[i].token==token)return r->slots+i;
    return NULL;
}
static int signature_valid(const HaCallbackSignature *s) {
    if(!s || s->result>HA_CALLBACK_F64 || s->count>HA_CALLBACK_ARGUMENTS)return 0;
    for(unsigned i=0;i<s->count;i++)if(s->arguments[i]<HA_CALLBACK_I32 || s->arguments[i]>HA_CALLBACK_F64)return 0;
    return 1;
}
static int matches(const HaCallbackSignature *a,const HaCallbackSignature *b) {
    if(!signature_valid(b) || a->result!=b->result || a->count!=b->count)return 0;
    for(unsigned i=0;i<a->count;i++)if(a->arguments[i]!=b->arguments[i])return 0;
    return 1;
}
HaCallbackStatus ha_callbacks_bind(HaContext *c,HaCallbackRegistry *r,HaCallbackGuard guard,void *state) {
    if(!c || !c->first || !r || !guard)return HA_CALLBACK_BAD_ARGUMENT;
    if(r->owner || find(c) || bound(r))return HA_CALLBACK_BUSY;
    if(!guard(c,state) || c->collecting)return HA_CALLBACK_WRONG_CONTEXT;
    for(unsigned j=0;j<HA_CALLBACK_CAPACITY;j++)if(r->slots[j].token || r->slots[j].delegate.owner || r->slots[j].error.owner)return HA_CALLBACK_BUSY;
    for(unsigned i=0;i<HA_CALLBACK_CONTEXTS;i++)if(!registries[i]) {
        r->owner=c;r->guard=guard;r->guard_state=state;registries[i]=r;return HA_CALLBACK_OK;
    }
    return HA_CALLBACK_LIMIT;
}
HaCallbackStatus ha_callbacks_unbind(HaContext *c,HaCallbackRegistry *r) {
    if(!bound(r) || r->owner!=c)return HA_CALLBACK_NOT_BOUND;
    if(!r->guard(c,r->guard_state) || c->collecting)return HA_CALLBACK_WRONG_CONTEXT;
    for(unsigned j=0;j<HA_CALLBACK_CAPACITY;j++)if(r->slots[j].token)return HA_CALLBACK_BUSY;
    for(unsigned i=0;i<HA_CALLBACK_CONTEXTS;i++)if(registries[i]==r)registries[i]=NULL;
    r->owner=NULL;r->guard=NULL;r->guard_state=NULL;return HA_CALLBACK_OK;
}
int32_t ha_callback_register(HaContext *c,HaObject *d,const HaType *type,const HaCallbackSignature *sig,HaCallbackVisitor visitor) {
    if(!c || !c->first || c->pending_exception)return 0;
    HaCallbackRegistry *r=find(c);
    if(!r || !r->guard(c,r->guard_state) || c->collecting || !signature_valid(sig) || !visitor) {
        ha_exception_raise(c,HA_EX_INVALID_OPERATION);return 0;
    }
    if(!ha_delegate_validate(c,d,type,(int32_t)sig->count))return 0;
    HaCallbackSlot *s=NULL;
    for(unsigned i=0;i<HA_CALLBACK_CAPACITY;i++)if(!r->slots[i].token){s=r->slots+i;break;}
    if(!s || next_token>INT32_MAX){ha_exception_raise(c,HA_EX_INVALID_OPERATION);return 0;}
    if(ha_handle_acquire(c,&s->delegate,d)!=HA_OK){ha_exception_raise(c,HA_EX_INVALID_OPERATION);return 0;}
    if(ha_handle_acquire(c,&s->error,NULL)!=HA_OK) {
        ha_handle_release(c,&s->delegate);ha_exception_raise(c,HA_EX_INVALID_OPERATION);return 0;
    }
    s->type=type;s->visitor=visitor;s->signature=*sig;s->marshal_signature=NULL;s->active=0;s->token=(int32_t)next_token++;
    return s->token;
}
int32_t ha_callback_unregister(HaContext *c,int32_t token) {
    HaCallbackRegistry *r=find(c);HaCallbackSlot *s=slot(r,token);
    if(!s)return HA_CALLBACK_INVALID_TOKEN;
    if(!r->guard(c,r->guard_state) || c->collecting)return HA_CALLBACK_WRONG_CONTEXT;
    if(s->active)return HA_CALLBACK_BUSY;
    ha_handle_release(c,&s->error);ha_handle_release(c,&s->delegate);
    s->token=0;s->type=NULL;s->visitor=NULL;s->marshal_signature=NULL;return HA_CALLBACK_OK;
}
int32_t ha_callback_is_registered(HaContext *c,int32_t token) { return slot(find(c),token)!=NULL; }
HaObject *ha_callback_take_exception(HaContext *c,int32_t token) {
    HaCallbackRegistry *r=find(c);HaCallbackSlot *s=slot(r,token);
    if(!s || s->active || !r->guard(c,r->guard_state) || c->collecting) {
        ha_exception_raise(c,HA_EX_INVALID_OPERATION);return NULL;
    }
    HaObject *error=ha_handle_get(&s->error);ha_handle_set(c,&s->error,NULL);return error;
}
HaCallbackStatus ha_callback_invoke(HaCallbackRegistry *r,int32_t token,const HaCallbackSignature *sig,
                                   const HaCallbackValue *arguments,HaCallbackValue *result) {
#define REJECT(status) do { if(result)result->u64=0;return (status); } while(0)
    if(!bound(r))REJECT(HA_CALLBACK_NOT_BOUND);
    HaContext *c=r->owner;
    if(!r->guard(c,r->guard_state) || c->collecting)REJECT(HA_CALLBACK_WRONG_CONTEXT);
    HaCallbackSlot *s=slot(r,token);
    if(!s)REJECT(HA_CALLBACK_INVALID_TOKEN);
    if(s->marshal_signature)REJECT(HA_CALLBACK_BAD_SIGNATURE);
    if(!matches(&s->signature,sig))REJECT(HA_CALLBACK_BAD_SIGNATURE);
    if((sig->count && !arguments) || (sig->result && !result))REJECT(HA_CALLBACK_BAD_ARGUMENT);
    if(s->active || ha_handle_get(&s->error))REJECT(HA_CALLBACK_BUSY);
    if(c->pending_exception)REJECT(HA_CALLBACK_PENDING_EXCEPTION);
    HaCallbackValue args[HA_CALLBACK_ARGUMENTS]={{0}},ignored={0};
    for(unsigned i=0;i<sig->count;i++)args[i]=arguments[i];
    if(!result)result=&ignored;
    result->u64=0;s->active=1;
    HaEhBoundary boundary;ha_eh_boundary_enter(c,&boundary);
    ha_delegate_visit(c,ha_handle_get(&s->delegate),s->type,s->visitor,args,result);
    ha_eh_boundary_leave(c,&boundary);
    HaCallbackStatus status=HA_CALLBACK_OK;
    if(c->pending_exception) {
        ha_handle_set(c,&s->error,c->pending_exception);ha_exception_clear(c);
        result->u64=0;status=HA_CALLBACK_EXCEPTION;
    }
    s->active=0;return status;
#undef REJECT
}
