/* Include the actual production body to reach its otherwise impractical
   generation boundary without adding a test seam to the shipped service. */
#include "../../framework/native/i2s.c"
static int acquired,released,fail_close;
static int open_model(const HexI2sSettings *settings,uintptr_t *handle,int *frame){(void)settings;*handle=1;*frame=2;acquired++;return -8;}
static int close_model(uintptr_t handle){if(handle!=1)return -8;if(fail_close){fail_close=0;return -8;}released++;return 0;}
static int transfer_model(uintptr_t h,int r,uint8_t *p,int n,int *out){(void)h;(void)r;(void)p;(void)n;(void)out;return -6;}
int generation_i2s(void){if(!ready){HexI2sOps value={1,open_model,transfer_model,close_model,0};if(hex_i2s_init(1,&value))return 1;}serial=INT_MAX-1;fail_close=1;int before=acquired;if(hex_i2s_open(1,16000,5,16,4,1,10000)!=-11 || acquired!=before+1 || released!=acquired-1)return 2;if(hex_i2s_open(1,16000,5,16,4,1,10000)!=-9 || released!=acquired)return 3;for(int i=0;i<2;i++)if(slots[i].token)return 4;return 0;}
