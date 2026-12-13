#include "nilframework_openthread.h"
#include "nilframework_callback_queue.h"
#include <limits.h>
#include <stdalign.h>
extern HaCallbackRegistry hex_callback_registry;
static HaCallbackQueue queue;
static HaCallbackQueueSlot slots[8];
alignas(8) static uint8_t payload[8][32];
static const HaMarshalSignature signature={&ha_mt_void,4,{&ha_mt_i32,&ha_mt_i32,&ha_mt_i32,&ha_mt_i32}};
typedef struct Packet { _Atomic int used;uint32_t ticket;int length;uint8_t address[16],data[HEX_OT_MAX_DATAGRAM]; } Packet;
static Packet packets[8];
static _Atomic uint32_t dropped;
static int32_t handle,next_handle=1,callback;
static uint32_t next_ticket;
static int dispatching,copy_ticket;
static int valid(int32_t h){return h>0 && h==handle;}
static void role_changed(int role) {
    HaCallbackValue args[4]={{.i32=0},{.i32=role},{.i32=0},{.i32=0}};
    if(ha_callback_queue_post(&queue,callback,&signature,args,0))atomic_fetch_add(&dropped,1);
}
static void received(const uint8_t *address,int port,const uint8_t *data,int length) {
    if(!address || length<0 || length>HEX_OT_MAX_DATAGRAM || (!data && length)){atomic_fetch_add(&dropped,1);return;}
    Packet *packet=NULL;
    for(unsigned i=0;i<8;i++)if(!atomic_load_explicit(&packets[i].used,memory_order_acquire)){packet=packets+i;break;}
    if(!packet){atomic_fetch_add(&dropped,1);return;}
    packet->ticket=++next_ticket;if(!packet->ticket)packet->ticket=++next_ticket;
    packet->length=length;
    for(int i=0;i<16;i++)packet->address[i]=address[i];
    for(int i=0;i<length;i++)packet->data[i]=data[i];
    atomic_store_explicit(&packet->used,1,memory_order_release);
    HaCallbackValue args[4]={{.i32=1},{.i32=(int32_t)packet->ticket},{.i32=length},{.i32=port}};
    if(ha_callback_queue_post(&queue,callback,&signature,args,packet->ticket)){atomic_store_explicit(&packet->used,0,memory_order_release);atomic_fetch_add(&dropped,1);}
}
static void consumed(void *state,int32_t token,uint32_t cookie,HaCallbackStatus status) {
    (void)state;(void)token;(void)status;
    for(unsigned i=0;cookie && i<8;i++)if(atomic_load_explicit(&packets[i].used,memory_order_acquire) && packets[i].ticket==cookie)atomic_store_explicit(&packets[i].used,0,memory_order_release);
}
int32_t hex_ot_open(int32_t token,int32_t port,const uint8_t *dataset,int32_t length) {
    if(handle || dispatching)return -3;
    if(token<=0 || port<1 || port>65535 || length<0 || length>254 || (!dataset && length))return -2;
    if(next_handle==INT32_MAX)return -9;
    if(ha_callback_queue_init(&queue,&hex_callback_registry,slots,payload,8,32))return -4;
    callback=token;atomic_store(&dropped,0);
    int status=hx_ot_start(dataset,length,port,role_changed,received);
    if(status){uint32_t removed;ha_callback_queue_clear_ex(&queue,&removed,consumed,NULL);ha_callback_queue_deinit(&queue);callback=0;return status;}
    handle=next_handle++;return handle;
}
int32_t hex_ot_close(int32_t h) {
    if(!valid(h))return -4;if(dispatching)return -3;
    int status=hx_ot_stop();if(status)return status; // producer quiescent before clearing.
    uint32_t removed;
    if(ha_callback_queue_clear_ex(&queue,&removed,consumed,NULL) || ha_callback_queue_deinit(&queue))return -11;
    handle=callback=0;return 0;
}
int32_t hex_ot_role(int32_t h){return valid(h) ? hx_ot_role() : -4;}
int32_t hex_ot_dropped(int32_t h){return valid(h) ? (int32_t)atomic_load(&dropped) : -4;}
int32_t hex_ot_send(int32_t h,const uint8_t *address,int32_t address_length,int32_t port,const uint8_t *data,int32_t length) {
    if(!valid(h))return -4;
    if(!address || address_length!=16 || port<1 || port>65535 || length<0 || length>HEX_OT_MAX_DATAGRAM || (!data && length))return -2;
    return hx_ot_send(address,port,data,length);
}
int32_t hex_ot_address(int32_t h,uint8_t *address,int32_t length){if(!valid(h))return -4;if(!address || length!=16)return -2;return hx_ot_address(address);}
int32_t hex_ot_copy(int32_t h,int32_t ticket,uint8_t *data,int32_t length,uint8_t *address,int32_t address_length) {
    if(!valid(h))return -4;
    if(!dispatching || ticket!=copy_ticket || !address || address_length!=16 || length<0 || (!data && length))return -2;
    for(unsigned i=0;i<8;i++)if(atomic_load_explicit(&packets[i].used,memory_order_acquire) && packets[i].ticket==(uint32_t)ticket && packets[i].length==length) {
        for(int j=0;j<16;j++)address[j]=packets[i].address[j];for(int j=0;j<length;j++)data[j]=packets[i].data[j];return 0;
    }
    return -4;
}
int32_t hex_ot_pump(int32_t h,int32_t budget,int32_t *token,int32_t *processed) {
    if(!valid(h))return -4;if(dispatching)return -3;if(budget<1 || budget>8 || !token || !processed)return -2;
    *token=*processed=0;dispatching=1;int status=0;
    for(int i=0;i<budget;i++) {
        uint32_t tail=atomic_load_explicit(&queue.tail,memory_order_relaxed),head=atomic_load_explicit(&queue.head,memory_order_acquire);
        if(head==tail)break;
        copy_ticket=(int32_t)queue.slots[tail%queue.capacity].cookie;
        HaQueueDelivery delivery;status=ha_callback_queue_dispatch_ex(&queue,1,&delivery,consumed,NULL);
        *processed+=(int32_t)delivery.processed;*token=delivery.token;if(status || !delivery.processed)break;
    }
    copy_ticket=0;dispatching=0;return status ? -100-status : 0;
}
