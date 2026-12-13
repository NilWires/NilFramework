#include "QueuedCallbacks.interop.h"
#include "nilframework_callback_queue.h"
#include <stdalign.h>
typedef HaNative_NilFramework_Samples_QueuedCallbacks_Packet Packet;
extern HaCallbackRegistry hex_callback_registry;
extern int hex_queue_guard_allowed;
static HaCallbackQueue queue;
static HaCallbackQueueSlot slots[4];
alignas(8) static uint8_t payload[4][256];
volatile int32_t hex_queue_contract_line;
typedef struct Job {HaBuffer buffer;uint32_t cookie;int live;} Job;
static Job jobs[8];
static uint32_t completed,cancelled,cleanup_errors;
static const HaType bytes={HA_RUNTIME_ABI,sizeof(HaSequence),0,NULL,HA_TYPE_VALUE_ARRAY,1,NULL};
static void cleanup(void *state,int32_t token,uint32_t cookie,HaCallbackStatus status) {
    (void)state;(void)token;
    for(unsigned i=0;i<8;i++)if(jobs[i].live && jobs[i].cookie==cookie) {
        if(!hex_queue_guard_allowed || ha_buffer_release(hex_callback_registry.owner,&jobs[i].buffer)!=HA_OK)cleanup_errors++;
        jobs[i].live=0;completed++;if(status==HA_CALLBACK_CANCELLED)cancelled++;return;
    }
    cleanup_errors++;
}
static const HaMarshalSignature wrong={&ha_mt_void,1,{&ha_mt_i32}};
int32_t hex_queue_init(void) {
    if(!HaNative_NilFramework_Samples_QueuedCallbacks_Packet_layout_valid())return 99;
    completed=cancelled=cleanup_errors=0;
    for(unsigned i=0;i<8;i++)if(jobs[i].live || jobs[i].buffer.handle.owner)return 98;
    return ha_callback_queue_init(&queue,&hex_callback_registry,slots,payload,4,256);
}
int32_t hex_queue_post(int32_t token,int32_t sequence,int32_t mode,int32_t code) {
    Job *job=NULL;
    for(unsigned i=0;i<8;i++)if(jobs[i].live && jobs[i].cookie==(uint32_t)sequence)return 97;
    for(unsigned i=0;i<8;i++)if(!jobs[i].live){job=jobs+i;break;}
    if(!job)return 96;
    HaSequence *buffer=ha_array_new(queue.context,&bytes,64);
    if(!buffer || ha_buffer_acquire(queue.context,&job->buffer,buffer,0,64,1)!=HA_OK)return 95;
    job->live=1;job->cookie=(uint32_t)sequence;
    uint8_t text[800]={0xce,0xbc,0,0xf0,0x9f,0x8c,0x8d},name[6]={'n','a','t','i','v','e'};
    if(mode==2)for(unsigned i=0;i<sizeof(text);i++)text[i]='x';
    if(mode==3){text[0]=0xc0;text[1]=0x80;}
    Packet packet={0};packet.f_Sequence=sequence;packet.f_Text=(HaUtf8View){text,mode==2 ? 800 : mode==3 ? 2 : 7};
    packet.f_Origin.f_Stamp=1234567890123LL+sequence;packet.f_Origin.f_Name=(HaUtf8View){name,6};
    HaCallbackValue args[2]={{.data=&packet},{.i32=code}};
    const HaMarshalSignature *sig=mode==4 ? &wrong : &HA_CALLBACK_SIGNATURE_NilFramework_Samples_QueuedCallbacks_Received;
    size_t allocations=queue.context->allocations,collections=queue.context->collections;
    HaContext *context=queue.context;
    /* Model an IRQ producer: owner guard rejects managed entry, and the context
     * pointer is deliberately unreadable. Posting must only copy native data. */
    hex_queue_guard_allowed=0;queue.context=(HaContext *)(uintptr_t)1;
    int status=ha_callback_queue_post(&queue,token,sig,args,(uint32_t)sequence);
    queue.context=context;hex_queue_guard_allowed=1;
    if(status)cleanup(NULL,token,(uint32_t)sequence,HA_CALLBACK_CANCELLED);
    if(context->allocations!=allocations || context->collections!=collections)return 98;
    for(unsigned i=0;i<sizeof(text);i++)text[i]=0;
    for(unsigned i=0;i<sizeof(name);i++)name[i]=0;
    packet.f_Sequence=-1;return status;
}
int32_t hex_queue_pump(int32_t budget,int32_t *token,int32_t *cookie,int32_t *count) {
    HaQueueDelivery d={0};int status=ha_callback_queue_dispatch_ex(&queue,(uint32_t)budget,&d,cleanup,NULL);
    *token=d.token;*cookie=(int32_t)d.cookie;*count=(int32_t)d.processed;return status;
}
int32_t hex_queue_pending(void) {HaQueueStats s;if(ha_callback_queue_stats(&queue,&s))return -1;return (int32_t)s.pending;}
int32_t hex_queue_clear(void) {uint32_t n=0;if(ha_callback_queue_clear_ex(&queue,&n,cleanup,NULL))return -1;return (int32_t)n;}
int32_t hex_queue_stop(void) {
    if(cleanup_errors || !completed || cancelled<3)return 99;
    for(unsigned i=0;i<8;i++)if(jobs[i].live || jobs[i].buffer.handle.owner)return 98;
    return ha_callback_queue_deinit(&queue);
}
int32_t hex_queue_collect(void) {return ha_collect(hex_callback_registry.owner);}
int32_t hex_queue_reenter(void) {
    HaQueueDelivery d;uint32_t n;
    return ha_callback_queue_dispatch(&queue,1,&d)!=HA_CALLBACK_BUSY || ha_callback_queue_clear(&queue,&n)!=HA_QUEUE_BUSY || ha_callback_queue_deinit(&queue)!=HA_QUEUE_BUSY;
}
int32_t hex_queue_contracts(int32_t token) {
#define CHECK(x) do{if(!(x)){hex_queue_contract_line=__LINE__;return __LINE__;}}while(0)
    CHECK(!hex_queue_pending());
    CHECK(ha_callback_queue_init(&queue,&hex_callback_registry,slots,payload,4,256)==HA_QUEUE_BUSY);
    HaCallbackQueue invalid={0};CHECK(ha_callback_queue_init(&invalid,&hex_callback_registry,slots,payload,3,256)==HA_QUEUE_ARGUMENT);
    CHECK(!hex_queue_post(token,70,0,0));
    CHECK(ha_callback_queue_deinit(&queue)==HA_QUEUE_BUSY);
    hex_queue_guard_allowed=0;HaQueueDelivery d;
    CHECK(ha_callback_queue_dispatch(&queue,1,&d)==HA_CALLBACK_WRONG_CONTEXT);hex_queue_guard_allowed=1;
    CHECK(hex_queue_pending()==1);
    ha_exception_raise(queue.context,HA_EX_ARGUMENT);
    CHECK(ha_callback_queue_dispatch(&queue,1,&d)==HA_CALLBACK_PENDING_EXCEPTION);
    ha_exception_clear(queue.context);CHECK(hex_queue_clear()==1);
    atomic_store(&queue.head,UINT32_MAX-1);atomic_store(&queue.tail,UINT32_MAX-1);
    CHECK(!hex_queue_post(token,71,0,0) && !hex_queue_post(token,72,0,0) && !hex_queue_post(token,73,0,0));
    CHECK(!ha_callback_queue_dispatch_ex(&queue,4,&d,cleanup,NULL) && d.processed==3 && d.cookie==73);
    HaQueueStats stats;CHECK(!ha_callback_queue_stats(&queue,&stats) && stats.high_water==4 && stats.full==1 && stats.oversize==1 && !stats.pending);
    CHECK(!cleanup_errors);
    return 0;
#undef CHECK
}
#if defined(_WIN32) && defined(__x86_64__)
__declspec(dllimport) void *CreateThread(void *,size_t,uint32_t (*)(void *),void *,uint32_t,uint32_t *);
__declspec(dllimport) uint32_t WaitForSingleObject(void *,uint32_t);
__declspec(dllimport) int CloseHandle(void *);
__declspec(dllimport) int SwitchToThread(void);
__declspec(dllimport) uint64_t GetTickCount64(void);
typedef struct Producer {int32_t token,count;_Atomic uint32_t stop;int error;} Producer;
static uint32_t produce(void *state) {
    Producer *p=state;static const uint8_t text[]={0xce,0xbc,0,0xf0,0x9f,0x8c,0x8d},name[]={'n','a','t','i','v','e'};
    for(int32_t i=0;i<p->count;i++) {
        Packet value={0};value.f_Sequence=10000+i;value.f_Text=(HaUtf8View){text,7};
        value.f_Origin.f_Stamp=1234567890123LL+value.f_Sequence;value.f_Origin.f_Name=(HaUtf8View){name,6};
        HaCallbackValue args[2]={{.data=&value},{.i32=0}};
        for(;;) {
            if(atomic_load_explicit(&p->stop,memory_order_acquire))return 0;
            int status=ha_callback_queue_post(&queue,p->token,&HA_CALLBACK_SIGNATURE_NilFramework_Samples_QueuedCallbacks_Received,args,(uint32_t)value.f_Sequence);
            if(!status)break;
            if(status!=HA_QUEUE_FULL){p->error=status;return 0;}
            SwitchToThread();
        }
    }
    return 0;
}
int32_t hex_queue_threaded(int32_t token,int32_t count) {
    Producer producer={token,count,0,0};uint32_t id;
    void *thread=CreateThread(NULL,0,produce,&producer,0,&id);if(!thread)return -1;
    int32_t total=0,error=0;uint64_t deadline=GetTickCount64()+60000;
    while(total<count) {
        HaQueueDelivery delivery;int status=ha_callback_queue_dispatch(&queue,8,&delivery);
        total+=(int32_t)delivery.processed;
        if(status || GetTickCount64()>deadline){error=status ? status : -2;break;}
        if(!delivery.processed)SwitchToThread();
    }
    atomic_store_explicit(&producer.stop,1,memory_order_release);
    /* Stop is checked between bounded copies. Join before stack state/queue
     * storage may be destroyed, including on the error path. */
    uint32_t joined=WaitForSingleObject(thread,UINT32_MAX);CloseHandle(thread);
    if(joined || producer.error || error)return -3;
    return total;
}
#else
int32_t hex_queue_threaded(int32_t token,int32_t count) {(void)token;(void)count;return 0;}
#endif
