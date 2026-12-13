/* Cancellation remains pending for several polls, as on worker-based SDKs. */
#define hex_managed_async_cancel immediate_cancel
#define hex_managed_async_poll immediate_poll
#include "../../platforms/rp2354/devices/async_managed.c"
#undef hex_managed_async_cancel
#undef hex_managed_async_poll
static int32_t requested_ticket;
static unsigned cancel_polls;
static int fault_mode,cancel_failed;
static int32_t fault_ticket;
void task_model_fault(int32_t mode,int32_t ticket){fault_mode=mode;fault_ticket=ticket;cancel_failed=0;}
int32_t task_model_recover(void){
    int32_t ticket=fault_ticket;fault_mode=cancel_failed=0;fault_ticket=0;requested_ticket=0;
    int error=immediate_cancel(ticket);return error?error:hex_managed_async_release(ticket);
}
int32_t hex_managed_async_cancel(int32_t ticket) {
    if(ticket==fault_ticket && fault_mode){cancel_failed=1;return -5;}
    int32_t state=0,result=0,count=0;
    int error=immediate_poll(ticket,&state,&result,&count);
    if(error || state)return error;
    if(requested_ticket==ticket)return -1;
    requested_ticket=ticket;cancel_polls=0;return 0;
}
int32_t hex_managed_async_poll(int32_t ticket,int32_t *state,int32_t *result,int32_t *count) {
    if(ticket==fault_ticket && (fault_mode==1 || cancel_failed))return -5;
    if(requested_ticket==ticket && ++cancel_polls>=4) {
        int error=immediate_cancel(ticket);if(error)return error;
        requested_ticket=0;
    }
    if(requested_ticket==ticket && ha_collect(context)!=HA_OK)__builtin_trap();
    return immediate_poll(ticket,state,result,count);
}
