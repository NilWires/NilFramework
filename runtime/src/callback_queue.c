#include "nilframework_callback_queue.h"
extern HaCallbackStatus ha_callback_check_internal(HaCallbackRegistry *);
static HaQueueStatus owner(HaCallbackQueue *q) {
    return !q || !q->registry || ha_callback_check_internal(q->registry)!=HA_CALLBACK_OK ? HA_QUEUE_WRONG_CONTEXT : HA_QUEUE_OK;
}
HaQueueStatus ha_callback_queue_init(HaCallbackQueue *q,HaCallbackRegistry *r,HaCallbackQueueSlot *slots,void *data,uint32_t capacity,uint32_t stride) {
    if(!q || !r || !slots || !data || !capacity || capacity>32 || (capacity&(capacity-1)) || stride<32 || stride>65536 || stride%8 || (uintptr_t)data%8)return HA_QUEUE_ARGUMENT;
    if(ha_callback_check_internal(r)!=HA_CALLBACK_OK)return HA_QUEUE_WRONG_CONTEXT;
    if(q->registry)return HA_QUEUE_BUSY;
    q->registry=r;q->context=r->owner;q->slots=slots;q->payload=data;q->capacity=capacity;q->stride=stride;q->dispatching=0;
    atomic_init(&q->head,0);atomic_init(&q->tail,0);atomic_init(&q->posted,0);atomic_init(&q->full,0);atomic_init(&q->oversize,0);atomic_init(&q->high_water,0);
    if(!atomic_is_lock_free(&q->head) || !atomic_is_lock_free(&q->tail)){q->registry=NULL;return HA_QUEUE_ARGUMENT;}
    return HA_QUEUE_OK;
}
HaQueueStatus ha_callback_queue_post(HaCallbackQueue *q,int32_t token,const HaMarshalSignature *sig,const HaCallbackValue *args,uint32_t cookie) {
    if(!q || !q->registry || token<=0 || !sig || sig->result!=&ha_mt_void || sig->count>4 || (sig->count && !args))return HA_QUEUE_ARGUMENT;
    uint32_t head=atomic_load_explicit(&q->head,memory_order_relaxed),tail=atomic_load_explicit(&q->tail,memory_order_acquire);
    if(head-tail>=q->capacity){atomic_fetch_add_explicit(&q->full,1,memory_order_relaxed);return HA_QUEUE_FULL;}
    HaCallbackQueueSlot *slot=q->slots+head%q->capacity;
    HaMarshalFrame frame={q->context,q->payload+(head%q->capacity)*q->stride,q->stride,0,0};
    for(uint32_t i=0;i<sig->count;i++) {
        const HaMarshalType *type=sig->arguments[i];
        if(!type || !type->kind || type->kind>HA_MARSHAL_STRUCT)return HA_QUEUE_ARGUMENT;
        slot->arguments[i].u64=0;void *target=&slot->arguments[i];const void *source=&args[i];
        if(type->kind>=HA_MARSHAL_STRING) {
            target=ha_marshal_alloc(&frame,type->native_bytes,type->native_alignment);
            if(!target){atomic_fetch_add_explicit(&q->oversize,1,memory_order_relaxed);return HA_QUEUE_CAPACITY;}
            slot->arguments[i].data=target;source=args[i].data;
        }
        int status=ha_marshal_clone(&frame,type,source,target);
        if(status){if(status==HA_MARSHAL_CAPACITY)atomic_fetch_add_explicit(&q->oversize,1,memory_order_relaxed);return status==HA_MARSHAL_CAPACITY ? HA_QUEUE_CAPACITY : HA_QUEUE_ARGUMENT;}
    }
    slot->signature=sig;slot->token=token;slot->cookie=cookie;slot->used=frame.used;
    uint32_t pending=head-tail+1,peak=atomic_load_explicit(&q->high_water,memory_order_relaxed);
    if(pending>peak)atomic_store_explicit(&q->high_water,pending,memory_order_relaxed);
    atomic_fetch_add_explicit(&q->posted,1,memory_order_relaxed);
    atomic_store_explicit(&q->head,head+1,memory_order_release);return HA_QUEUE_OK;
}
HaCallbackStatus ha_callback_queue_dispatch_ex(HaCallbackQueue *q,uint32_t budget,HaQueueDelivery *delivery,HaQueueComplete completed,void *state) {
    if(!delivery || !budget)return HA_CALLBACK_BAD_ARGUMENT;
    *delivery=(HaQueueDelivery){0};
    if(!q || !q->registry)return HA_CALLBACK_NOT_BOUND;
    HaCallbackStatus status=ha_callback_check_internal(q->registry);if(status)return status;
    if(q->dispatching)return HA_CALLBACK_BUSY;
    if(q->context->pending_exception)return HA_CALLBACK_PENDING_EXCEPTION;
    q->dispatching=1;
    while(delivery->processed<budget) {
        uint32_t tail=atomic_load_explicit(&q->tail,memory_order_relaxed),head=atomic_load_explicit(&q->head,memory_order_acquire);
        if(head==tail)break;
        HaCallbackQueueSlot *slot=q->slots+tail%q->capacity;
        HaMarshalFrame frame={q->context,q->payload+(tail%q->capacity)*q->stride,q->stride,slot->used,0};
        delivery->token=slot->token;delivery->cookie=slot->cookie;
        status=ha_callback_invoke_marshaled(q->registry,slot->token,&frame,slot->signature,slot->arguments,NULL);
        delivery->processed++;delivery->status=status;
        if(completed)completed(state,slot->token,slot->cookie,status);
        atomic_store_explicit(&q->tail,tail+1,memory_order_release);
        if(status)break;
    }
    q->dispatching=0;return status;
}
HaCallbackStatus ha_callback_queue_dispatch(HaCallbackQueue *q,uint32_t budget,HaQueueDelivery *delivery) {return ha_callback_queue_dispatch_ex(q,budget,delivery,NULL,NULL);}
HaQueueStatus ha_callback_queue_clear_ex(HaCallbackQueue *q,uint32_t *removed,HaQueueComplete completed,void *state) {
    HaQueueStatus status=owner(q);if(status)return status;
    if(q->dispatching)return HA_QUEUE_BUSY;
    uint32_t head=atomic_load_explicit(&q->head,memory_order_acquire),tail=atomic_load_explicit(&q->tail,memory_order_relaxed);
    if(removed)*removed=head-tail;
    q->dispatching=1;
    if(completed)for(uint32_t index=tail;index!=head;index++) {
        HaCallbackQueueSlot *slot=q->slots+index%q->capacity;
        completed(state,slot->token,slot->cookie,HA_CALLBACK_CANCELLED);
    }
    atomic_store_explicit(&q->tail,head,memory_order_release);q->dispatching=0;return HA_QUEUE_OK;
}
HaQueueStatus ha_callback_queue_clear(HaCallbackQueue *q,uint32_t *removed) {return ha_callback_queue_clear_ex(q,removed,NULL,NULL);}
HaQueueStatus ha_callback_queue_deinit(HaCallbackQueue *q) {
    HaQueueStatus status=owner(q);if(status)return status;
    if(q->dispatching || atomic_load_explicit(&q->head,memory_order_acquire)!=atomic_load_explicit(&q->tail,memory_order_relaxed))return HA_QUEUE_BUSY;
    q->registry=NULL;q->context=NULL;q->slots=NULL;q->payload=NULL;q->capacity=q->stride=0;return HA_QUEUE_OK;
}
HaQueueStatus ha_callback_queue_stats(HaCallbackQueue *q,HaQueueStats *out) {
    if(!out)return HA_QUEUE_ARGUMENT;
    HaQueueStatus status=owner(q);if(status)return status;
    uint32_t tail=atomic_load_explicit(&q->tail,memory_order_relaxed),head=atomic_load_explicit(&q->head,memory_order_acquire);
    *out=(HaQueueStats){atomic_load_explicit(&q->posted,memory_order_relaxed),atomic_load_explicit(&q->full,memory_order_relaxed),atomic_load_explicit(&q->oversize,memory_order_relaxed),atomic_load_explicit(&q->high_water,memory_order_relaxed),head-tail,q->capacity,q->stride};return HA_QUEUE_OK;
}
