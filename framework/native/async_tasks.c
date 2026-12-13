#if defined(NILFRAMEWORK_STM32_G0)
#include "async_tasks_owner.inc"
#else
#include "nilframework_callback_queue.h"
#include <stdalign.h>
extern HaCallbackRegistry hex_callback_registry;
extern int32_t hex_managed_async_poll(int32_t,int32_t *,int32_t *,int32_t *);
static HaCallbackQueue queue;
static HaCallbackQueueSlot messages[4];
alignas(8) static uint8_t storage[4][32];
typedef struct Watch {int32_t ticket,token;int posted;} Watch;
static Watch watches[4];
static const HaMarshalSignature signature={&ha_mt_void,4,{&ha_mt_i32,&ha_mt_i32,&ha_mt_i32,&ha_mt_i32}};
static int idle(void) {
    if(!queue.registry)return 0;
    for(unsigned i=0;i<4;i++)if(watches[i].ticket)return 0;
    HaQueueStats s;if(ha_callback_queue_stats(&queue,&s) || s.pending)return 0;
    return ha_callback_queue_deinit(&queue);
}
int32_t hex_tasks_watch(int32_t ticket,int32_t token) {
    if(ticket<=0 || token<=0)return -1;
    if(!queue.registry && ha_callback_queue_init(&queue,&hex_callback_registry,messages,storage,4,32))return -2;
    for(unsigned i=0;i<4;i++)if(watches[i].ticket==ticket)return -3;
    for(unsigned i=0;i<4;i++)if(!watches[i].ticket){watches[i]=(Watch){ticket,token,0};return 0;}
    return -4;
}
int32_t hex_tasks_unwatch(int32_t ticket) {
    for(unsigned i=0;i<4;i++)if(watches[i].ticket==ticket)watches[i]=(Watch){0};
    return idle();
}
static void delivered(void *state,int32_t token,uint32_t ticket,HaCallbackStatus status) {
    (void)state;(void)status;
    for(unsigned i=0;i<4;i++)if(watches[i].ticket==(int32_t)ticket && watches[i].token==token)watches[i]=(Watch){0};
}
int32_t hex_tasks_pump(void) {
    if(!queue.registry)return 0;
    for(unsigned i=0;i<4;i++)if(watches[i].ticket && !watches[i].posted) {
        int32_t state=0,result=0,count=0;
        int status=hex_managed_async_poll(watches[i].ticket,&state,&result,&count);
        if(status<0){state=2;result=status;count=0;}
        if(!state)continue;
        HaCallbackValue args[4]={{.i32=watches[i].ticket},{.i32=state},{.i32=result},{.i32=count}};
        status=ha_callback_queue_post(&queue,watches[i].token,&signature,args,(uint32_t)watches[i].ticket);
        if(!status)watches[i].posted=1;
        else if(status!=HA_QUEUE_FULL)return -5;
    }
    uint32_t processed=0;
    for(unsigned i=0;i<4;i++) {
        HaQueueDelivery message;int status=ha_callback_queue_dispatch_ex(&queue,1,&message,delivered,NULL);
        processed+=message.processed;
        if(status && status!=HA_CALLBACK_INVALID_TOKEN)return -status;
        if(!message.processed)break;
    }
    if(idle())return -6;
    return (int32_t)processed;
}
#endif
