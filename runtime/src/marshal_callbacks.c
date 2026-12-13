#include "nilframework_marshalling.h"
extern HaCallbackRegistry *ha_callback_registry_internal(HaContext *);
extern HaCallbackStatus ha_callback_check_internal(HaCallbackRegistry *);
int32_t ha_marshal_export_allowed(HaMarshalFrame *frame) {
    return frame && frame->context && frame->data && frame->used<=frame->capacity &&
        ha_callback_check_internal(ha_callback_registry_internal(frame->context))==HA_CALLBACK_OK;
}
void ha_marshal_export_end(HaMarshalFrame *frame,uint32_t checkpoint,int32_t status) {
    if(status)frame->used=checkpoint;
    frame->active--;
}
static HaCallbackSlot *get(HaCallbackRegistry *r,int32_t token) {
    for(unsigned i=0;i<HA_CALLBACK_CAPACITY;i++)if(token>0 && r->slots[i].token==token)return r->slots+i;
    return NULL;
}
static int signature_valid(const HaMarshalSignature *s) {
    if(!s || !s->result || s->count>4)return 0;
    if(s->result->kind>8)return 0;
    for(uint32_t i=0;i<s->count;i++)if(!s->arguments[i] || !s->arguments[i]->kind || s->arguments[i]->kind>8)return 0;
    return 1;
}
int32_t ha_callback_register_marshaled(HaContext *c,HaObject *v,const HaType *type,const HaMarshalSignature *sig,HaCallbackVisitor visit) {
    if(!signature_valid(sig)){ha_exception_raise(c,HA_EX_ARGUMENT);return 0;}
    HaCallbackSignature numeric={0,0,{1,1,1,1}};numeric.count=sig->count;
    int32_t token=ha_callback_register(c,v,type,&numeric,visit);
    if(token)get(ha_callback_registry_internal(c),token)->marshal_signature=sig;
    return token;
}
HaCallbackStatus ha_callback_invoke_marshaled(HaCallbackRegistry *r,int32_t token,HaMarshalFrame *frame,
    const HaMarshalSignature *signature,const HaCallbackValue *arguments,HaCallbackValue *result) {
    HaCallbackStatus status=ha_callback_check_internal(r);if(status)return status;
    HaCallbackSlot *s=get(r,token);if(!s)return HA_CALLBACK_INVALID_TOKEN;
    if(!signature_valid(signature) || !s->marshal_signature || signature->count!=s->marshal_signature->count ||
       signature->result!=s->marshal_signature->result)return HA_CALLBACK_BAD_SIGNATURE;
    for(uint32_t i=0;i<signature->count;i++)if(signature->arguments[i]!=s->marshal_signature->arguments[i])return HA_CALLBACK_BAD_SIGNATURE;
    if(!frame || frame->context!=r->owner || !frame->data || frame->used>frame->capacity ||
       (signature->count && !arguments) || (signature->result->kind && !result))return HA_CALLBACK_BAD_ARGUMENT;
    if(s->active || ha_handle_get(&s->error))return HA_CALLBACK_BUSY;
    if(r->owner->pending_exception)return HA_CALLBACK_PENDING_EXCEPTION;
    HaCallbackValue args[5]={{0}},output={0};
    for(uint32_t i=0;i<signature->count;i++)args[i]=arguments[i];
    const HaMarshalType *return_type=signature->result;
    void *target=NULL;
    if(return_type->kind>=HA_MARSHAL_STRING) {
        target=result->data;
        if(!ha_marshal_contains(frame,target,return_type->native_bytes) || (uintptr_t)target%return_type->native_alignment)return HA_CALLBACK_BAD_ARGUMENT;
    }
    for(uint32_t i=0;i<signature->count;i++)if(signature->arguments[i]->kind>=HA_MARSHAL_STRING &&
        ha_marshal_validate(frame,signature->arguments[i],args[i].data,target,target ? return_type->native_bytes : 0))return HA_CALLBACK_BAD_ARGUMENT;
    uint32_t checkpoint=frame->used;
    if(target) {
        output.data=ha_marshal_alloc(frame,return_type->native_bytes,return_type->native_alignment);
        if(!output.data)return HA_CALLBACK_BAD_ARGUMENT;
        for(uint32_t i=0;i<return_type->native_bytes;i++)((uint8_t *)output.data)[i]=0;
    }
    args[4].data=frame;frame->active++;s->active=1;
    HaEhBoundary boundary;ha_eh_boundary_enter(r->owner,&boundary);
    ha_delegate_visit(r->owner,ha_handle_get(&s->delegate),s->type,s->visitor,args,&output);
    ha_eh_boundary_leave(r->owner,&boundary);
    if(r->owner->pending_exception) {
        ha_handle_set(r->owner,&s->error,r->owner->pending_exception);ha_exception_clear(r->owner);
        frame->used=checkpoint;
        if(target)for(uint32_t i=0;i<return_type->native_bytes;i++)((uint8_t *)target)[i]=0;
        else if(result)result->u64=0;
        status=HA_CALLBACK_EXCEPTION;
    } else if(target) {
        for(uint32_t i=0;i<return_type->native_bytes;i++)((uint8_t *)target)[i]=((uint8_t *)output.data)[i];
    } else if(result)*result=output;
    s->active=0;frame->active--;return status;
}
