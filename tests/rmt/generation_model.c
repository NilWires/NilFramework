#include "../../framework/native/rmt.c"
static int acquired,released,fail_close;
static int open_model(const int32_t *c,uintptr_t *h){(void)c;*h=1;acquired++;return -8;}
static int close_model(uintptr_t h){if(h!=1)return -8;if(fail_close){fail_close=0;return -8;}released++;return 0;}
static int send_model(uintptr_t h,const uint8_t *p,int n,int wait){(void)h;(void)p;(void)n;(void)wait;return -6;}
static int start_model(uintptr_t h,int start){(void)h;(void)start;return -6;}
static int receive_model(uintptr_t h,uint8_t *p,int n,int timeout,int *out){(void)h;(void)p;(void)n;(void)timeout;(void)out;return -6;}
static int idle_model(uintptr_t h){(void)h;return -6;}
int generation_rmt(void){if(!ready){HexRmtOps value={1,open_model,close_model,send_model,start_model,receive_model,idle_model,0};if(hex_rmt_init(1,&value))return 1;}serial=INT_MAX-1;fail_close=1;int before=acquired;int32_t c[18]={0,1,1000000,1,0,0,1,38000,0x42040000,0,1,0,1,0,0,0,0,0};if(hex_rmt_open(c,18)!=-11 || acquired!=before+1 || released!=acquired-1)return 2;if(hex_rmt_open(c,18)!=-9 || released!=acquired)return 3;for(int i=0;i<4;i++)if(slots[i].token)return 4;return 0;}
