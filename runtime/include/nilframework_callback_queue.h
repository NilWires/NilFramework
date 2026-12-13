#ifndef NILFRAMEWORK_CALLBACK_QUEUE_H
#define NILFRAMEWORK_CALLBACK_QUEUE_H
#include "nilframework_marshalling.h"
#include <stdatomic.h>
#ifdef __cplusplus
#error Include this C11 queue header in a C adapter; expose a C ABI to C++ callers
#endif
#define HA_CALLBACK_QUEUE_ABI 1u
typedef enum {HA_QUEUE_OK=0,HA_QUEUE_ARGUMENT=1,HA_QUEUE_FULL=2,HA_QUEUE_CAPACITY=3,
              HA_QUEUE_WRONG_CONTEXT=4,HA_QUEUE_BUSY=5} HaQueueStatus;
typedef struct HaCallbackQueueSlot {
    const HaMarshalSignature *signature;
    int32_t token;
    uint32_t cookie,used;
    HaCallbackValue arguments[4];
} HaCallbackQueueSlot;
/* Exactly one producer at a time (ISR, native worker, or externally serialized callers) and one owner-context consumer.
 * Immutable configuration and source descriptors outlive the queue. Producers
 * are stopped before clear/deinit/unbind/context destruction. No GC refs here. */
typedef struct HaCallbackQueue {
    HaCallbackRegistry *registry;
    HaContext *context;
    HaCallbackQueueSlot *slots;
    uint8_t *payload;
    uint32_t capacity,stride,dispatching;
    _Atomic uint32_t head,tail,posted,full,oversize,high_water;
} HaCallbackQueue;
typedef struct HaQueueDelivery {int32_t token;uint32_t cookie,processed;HaCallbackStatus status;} HaQueueDelivery;
typedef struct HaQueueStats {uint32_t posted,full,oversize,high_water,pending,capacity,payload_bytes;} HaQueueStats;
/* Optional owner-context native cleanup; called exactly once per consumed
 * event, including a stale token/exception, or CANCELLED during clear_ex.
 * No C++ unwinding or direct managed reentry from this cleanup hook. */
typedef void (*HaQueueComplete)(void *,int32_t,uint32_t,HaCallbackStatus);
HaQueueStatus ha_callback_queue_init(HaCallbackQueue *,HaCallbackRegistry *,HaCallbackQueueSlot *,void *,uint32_t,uint32_t);
/* Producer only: bounded deep copy. Never enters managed code or reads heap. */
HaQueueStatus ha_callback_queue_post(HaCallbackQueue *,int32_t,const HaMarshalSignature *,const HaCallbackValue *,uint32_t);
/* Owner only: drain <=budget, stop at first failure so its exception can be
 * observed before another invocation. Only void-result callbacks are queued. */
HaCallbackStatus ha_callback_queue_dispatch(HaCallbackQueue *,uint32_t,HaQueueDelivery *);
HaCallbackStatus ha_callback_queue_dispatch_ex(HaCallbackQueue *,uint32_t,HaQueueDelivery *,HaQueueComplete,void *);
HaQueueStatus ha_callback_queue_clear(HaCallbackQueue *,uint32_t *);
HaQueueStatus ha_callback_queue_clear_ex(HaCallbackQueue *,uint32_t *,HaQueueComplete,void *);
HaQueueStatus ha_callback_queue_deinit(HaCallbackQueue *);
HaQueueStatus ha_callback_queue_stats(HaCallbackQueue *,HaQueueStats *);
#endif
