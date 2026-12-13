#include "nilframework_rmt.h"
#include "../native-events/model.c"
static int active[2],rx[2],running[2],busy[2],pins[2],opens,closes,fault,queued,last_length;
static uint8_t native_copy[32768];static int copied;
void rmt_model_fault(int value){fault=value;}void rmt_model_queue(void){queued=1;}
int rmt_model_last(int index){return index==-1?last_length:index>=0 && index<last_length?native_copy[index]:-1;}
int rmt_model_complete(void){for(int i=0;i<2;i++)if(busy[i]){busy[i]=0;if(!copied || (native_copy[0]!=10 && last_length==4))return 1;}copied=0;return 0;}
static int open_rmt(const int32_t *config,uintptr_t *out){int i;for(i=0;i<2;i++)if(!active[i])break;if(i==2)return -3;active[i]=1;rx[i]=config[0];pins[i]=config[1];opens++;*out=(uintptr_t)(i+1);if(fault==8){fault=0;return 1;}if(fault==1 || fault==2){if(fault==1)fault=0;return -8;}return 0;}
static int close_rmt(uintptr_t handle){int i=(int)handle-1;if(i<0 || i>1 || !active[i])__builtin_trap();if(fault==7){fault=0;return 1;}if(fault==2 || fault==3){fault=0;return -8;}active[i]=running[i]=busy[i]=0;closes++;copied=0;return 0;}
static int send_rmt(uintptr_t handle,const uint8_t *data,int bytes,int wait){int i=(int)handle-1;if(!active[i] || rx[i])__builtin_trap();if(busy[i])return -3;if(fault==9){fault=0;return 1;}if(fault==4){fault=0;return -8;}last_length=bytes;for(int n=0;n<bytes;n++)native_copy[n]=data[n];if(!wait){busy[i]=1;copied=1;}if(bytes==4 && data[0]==10 && data[1]==128)for(int j=0;j<2;j++)if(active[j] && rx[j] && running[j])queued=1;return 0;}
static int start_rmt(uintptr_t handle,int start){int i=(int)handle-1;if(!active[i] || !rx[i] || running[i]==start)__builtin_trap();running[i]=start;return 0;}
static int receive_rmt(uintptr_t handle,uint8_t *data,int capacity,int timeout,int *bytes){int i=(int)handle-1;if(!active[i] || !rx[i] || ((timeout==-1)!=running[i]) || capacity<4)__builtin_trap();if(fault==5){fault=0;*bytes=3;return 0;}if(fault==6){fault=0;return -7;}*bytes=0;if(queued){data[0]=0x44;data[1]=0x82;data[2]=data[3]=0;*bytes=4;queued=0;}return 0;}
static int idle_rmt(uintptr_t handle){int i=(int)handle-1;if(!active[i] || rx[i])__builtin_trap();return !busy[i];}
static int change_rmt(uintptr_t handle,const int32_t *config){int i=(int)handle-1;if(!active[i] || rx[i]!=config[0])__builtin_trap();if(busy[i])return -3;pins[i]=config[1];return 0;}
static int contracts(void){HexRmtOps value={2,open_rmt,close_rmt,send_rmt,start_rmt,receive_rmt,idle_rmt,change_rmt};if(hex_rmt_init(0,&value)!=-2 || hex_rmt_init(1,0)!=-2 || hex_rmt_init(1,&value))return 1;value.open=0;if(hex_rmt_init(1,&value)!=-3)return 2;int32_t config[18]={0,1,1000000,1,0,0,1,38000,0x42040000,0,1,0,1,0,0,0,0,0};int token=hex_rmt_open(config,18);config[1]=2;if(token<1 || hex_rmt_open(config,17)!=-2 || hex_rmt_send(token,0,4,1)!=-2 || hex_rmt_send(token,0,0,1)!=0 || hex_rmt_receive(token,0,4,0)!=-2 || hex_rmt_start(token,1)!=-2 || hex_rmt_close(token) || hex_rmt_close(token)!=-4 || opens!=closes)return 3;fault=8;if(hex_rmt_open(config,18)!=-8 || opens!=closes)return 4;token=hex_rmt_open(config,18);uint8_t data[4]={0};fault=9;if(token<1 || hex_rmt_send(token,data,4,1)!=-8 || hex_rmt_send(token,data,4,1)!=-4)return 5;fault=7;if(hex_rmt_close(token)!=-8 || hex_rmt_send(token,data,4,1)!=-4 || hex_rmt_close(token) || opens!=closes)return 6;return 0;}
int run_rmt(void){static int initialized;if(!initialized){
#ifndef RMT_MODEL_UNAVAILABLE
 int result=contracts();if(result)return 20000+result;
#else
 (void)contracts;
#endif
 initialized=1;}int result=run_events();return result?result:(opens!=closes || active[0] || active[1] || busy[0] || busy[1] || fault || copied)?9:0;}
