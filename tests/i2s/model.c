#include "nilframework_i2s.h"
#include "../native-events/model.c"
static int active[2],opened,closed,fault,calls,debug_state;static unsigned positions[2];static int routes[2][5];
void i2s_model_fault(int value){fault=value;}void i2s_model_debug(int value){debug_state=value;}int i2s_model_calls(void){return calls;}
#ifndef I2S_MODEL_NO_AGENT
int ha_usb_debug_attached(void){return debug_state;}
#endif
int32_t hex_esp32_bus_function(int32_t function,int32_t pin,int32_t write){(void)function;(void)pin;(void)write;return -6;}
int32_t hex_esp32_uart_function(int32_t function,int32_t pin,int32_t write){(void)function;(void)pin;(void)write;return -6;}
int32_t hex_esp32_analog_function(int32_t function,int32_t pin,int32_t write){(void)function;(void)pin;(void)write;return -6;}
static int open_audio(const HexI2sSettings *settings,uintptr_t *out,int *frame){if(settings->bus>2)return -6;int i=settings->bus-1;if(active[i])return -3;active[i]=1;opened++;positions[i]=0;*out=(uintptr_t)(i+1);*frame=settings->bits==24?4:settings->bits/8;if(settings->channels==0)*frame*=2;if(fault==8){fault=0;return 1;}if(fault==1 || fault==5){if(fault==1)fault=0;return -8;}return 0;}
static int transfer(uintptr_t handle,int read,uint8_t *data,int length,int *count){int i=(int)handle-1;if(i<0 || i>1 || !active[i])__builtin_trap();calls++;if(fault==9){fault=0;return 1;}if(fault==2){fault=0;*count=length/2;return -7;}if(fault==6){fault=0;*count=length-1;return 0;}if(read)for(int n=0;n<length;n++)data[n]=(uint8_t)(0xa0+(positions[i]+(unsigned)n)%32);positions[i]+=(unsigned)length;*count=length;return 0;}
static int close_audio(uintptr_t handle){int i=(int)handle-1;if(i<0 || i>1 || !active[i])__builtin_trap();if(fault==7){fault=0;return 1;}if(fault==4 || fault==5){fault=0;return -8;}active[i]=0;closed++;return 0;}
static int route(int bus,int signal,int pin,int write){if(bus>2)return -6;if(write)routes[bus-1][signal]=pin;return write?0:routes[bus-1][signal];}
static int contracts(void){HexI2sOps value={2,open_audio,transfer,close_audio,route};if(hex_i2s_init(0,&value)!=-2 || hex_i2s_init(1,0)!=-2 || hex_i2s_init(1,&value)!=0)return 1;value.open=0;if(hex_i2s_init(1,&value)!=-3)return 2;int a=hex_i2s_open(1,16000,5,16,4,1,10000),b=hex_i2s_open(2,16000,9,8,4,1,10000);if(a<1 || b<=a || hex_i2s_open(1,16000,5,16,4,1,10000)!=-3 || hex_i2s_open(3,16000,5,16,4,1,10000)!=-9)return 3;uint8_t data[8]={0};if(hex_i2s_transfer(a,1,data,8,0,4)!=-2 || hex_i2s_transfer(a,0,data,8,7,4)!=-2 || hex_i2s_transfer(a,0,data,8,0,3)!=-2 || hex_i2s_transfer(a,0,data,8,1,4)!=0 || hex_i2s_function(393474,12,1)!=-3)return 4;if(hex_i2s_close(a)!=0 || hex_i2s_close(a)!=-4 || hex_i2s_close(b)!=0 || opened!=closed)return 5;fault=8;if(hex_i2s_open(1,16000,5,16,4,1,10000)!=-8 || opened!=closed)return 6;a=hex_i2s_open(1,16000,5,16,4,1,10000);fault=9;if(a<1 || hex_i2s_transfer(a,0,data,8,0,4)!=-8 || hex_i2s_transfer(a,0,data,8,0,4)!=-4)return 7;fault=7;if(hex_i2s_close(a)!=-8 || hex_i2s_transfer(a,0,data,8,0,4)!=-4 || hex_i2s_close(a)!=0 || opened!=closed)return 8;return 0;}
int run_i2s(void){static int setup;if(!setup){for(int i=0;i<2;i++)for(int j=0;j<5;j++)routes[i][j]=-1;
#ifndef I2S_MODEL_UNAVAILABLE
 int result=contracts();if(result)return 20000+result;
#else
 (void)contracts;
#endif
 setup=1;}int result=run_events();return result?result:(opened!=closed || active[0] || active[1] || fault)?9:0;}
