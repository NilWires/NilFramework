/* Cortex-M0+ device completions: both producer (poll) and consumer run on
 * the guarded owner context. No ISR/native worker publishes into this queue.
 * Keep the runtime's genuinely lock-free callback queue contract unchanged. */
#include "nilframework_marshalling.h"
#include <stdalign.h>
extern HaCallbackRegistry hex_callback_registry;
extern int32_t hex_managed_async_poll(int32_t,int32_t *,int32_t *,int32_t *);
typedef struct {int32_t ticket,token,state,result,count;} OwnerWatch;
static OwnerWatch watches[4];
static int dispatching;
static const HaMarshalSignature signature={&ha_mt_void,4,{&ha_mt_i32,&ha_mt_i32,&ha_mt_i32,&ha_mt_i32}};
static int allowed(void){return hex_callback_registry.owner && hex_callback_registry.guard && hex_callback_registry.guard(hex_callback_registry.owner,hex_callback_registry.guard_state);}
int32_t hex_tasks_watch(int32_t ticket,int32_t token){
 if(!allowed())return -2;if(ticket<=0 || token<=0)return -1;
 for(int i=0;i<4;i++)if(watches[i].ticket==ticket)return -3;
 for(int i=0;i<4;i++)if(!watches[i].ticket){watches[i]=(OwnerWatch){.ticket=ticket,.token=token};return 0;}
 return -4;
}
int32_t hex_tasks_unwatch(int32_t ticket){if(!allowed())return -2;for(int i=0;i<4;i++)if(watches[i].ticket==ticket)watches[i]=(OwnerWatch){0};return 0;}
int32_t hex_tasks_pump(void){
 if(!hex_callback_registry.owner){for(int i=0;i<4;i++)if(watches[i].ticket)return -2;return 0;}
 if(!allowed())return -2;if(dispatching)return -3;if(hex_callback_registry.owner->pending_exception)return -HA_CALLBACK_PENDING_EXCEPTION;
 OwnerWatch ready[4]={0};
 for(int i=0;i<4;i++)if(watches[i].ticket){
  int32_t state=0,result=0,count=0;int e=hex_managed_async_poll(watches[i].ticket,&state,&result,&count);
  if(e<0){state=2;result=e;count=0;}
  if(state)ready[i]=(OwnerWatch){watches[i].ticket,watches[i].token,state,result,count};
 }
 dispatching=1;int processed=0;
 for(int i=0;i<4;i++)if(ready[i].ticket && ready[i].ticket==watches[i].ticket && ready[i].token==watches[i].token){
  OwnerWatch current=ready[i];alignas(8) uint8_t payload[32];HaMarshalFrame frame={hex_callback_registry.owner,payload,sizeof(payload),0,0};
  HaCallbackValue args[4]={{.i32=current.ticket},{.i32=current.state},{.i32=current.result},{.i32=current.count}};
  HaCallbackStatus status=ha_callback_invoke_marshaled(&hex_callback_registry,current.token,&frame,&signature,args,NULL);processed++;
  if(watches[i].ticket==current.ticket && watches[i].token==current.token)watches[i]=(OwnerWatch){0};
  if(status && status!=HA_CALLBACK_INVALID_TOKEN){dispatching=0;return -(int)status;}
 }
 dispatching=0;return processed;
}
