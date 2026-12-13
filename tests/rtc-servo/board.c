#define i2c_write_blocking_until fixture_i2c_write
#define i2c_read_blocking_until fixture_i2c_read
#include "../analog/board.c"
#undef i2c_write_blocking_until
#undef i2c_read_blocking_until
static uint8_t registers[64];static int selected_register,fault;
void rtc_model_fault(int mode){fault=mode;}
void rtc_model_set_reg(int n,int value){if(n>=0&&n<64)registers[n]=(uint8_t)value;}
void rtc_model_reset(void){for(int i=0;i<64;i++)registers[i]=0;registers[0x11]=25;registers[0x12]=64;selected_register=0;fault=0;}
int rtc_model_reg(int n){return n>=0&&n<64?registers[n]:-1;}
int i2c_write_blocking_until(i2c_inst_t*i,uint8_t address,const uint8_t*bytes,size_t n,bool nostop,absolute_time_t timeout){(void)i;(void)nostop;(void)timeout;if(fault==1||address!=0x68||n<1||bytes[0]>=64||n>65u-bytes[0])return -1;selected_register=bytes[0];for(size_t j=1;j<n;j++)registers[selected_register++]=bytes[j];return(int)n;}
int i2c_read_blocking_until(i2c_inst_t*i,uint8_t address,uint8_t*bytes,size_t n,bool nostop,absolute_time_t timeout){(void)i;(void)nostop;(void)timeout;if(fault==2||address!=0x68||selected_register<0||n>(size_t)(64-selected_register))return -1;for(size_t j=0;j<n;j++)bytes[j]=registers[selected_register++];return(int)n;}
