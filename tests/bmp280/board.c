#define i2c_write_blocking_until fixture_i2c_write
#define i2c_read_blocking_until fixture_i2c_read
#include "../analog/board.c"
#undef i2c_write_blocking_until
#undef i2c_read_blocking_until
static uint8_t registers[256];
static unsigned selected_register;
static void coefficient(unsigned reg,int value){registers[reg]=(uint8_t)value;registers[reg+1]=(uint8_t)((unsigned)value>>8);}
void bmp_model_reset(void){
 for(unsigned i=0;i<256;i++)registers[i]=0;
 registers[0xd0]=0x58;selected_register=0;
 /* Bosch compensation example, mirrored in the pinned upstream unit test. */
 static const int values[]={27504,26435,-1000,36477,-10685,3024,2855,140,-7,15500,-14600,6000};
 for(unsigned i=0;i<12;i++)coefficient(0x88+i*2,values[i]);
 registers[0xfa]=0x7e;registers[0xfb]=0xed;registers[0xfc]=0;
 registers[0xf7]=0x65;registers[0xf8]=0x5a;registers[0xf9]=0xc0;
}
void bmp_model_identity(int id){registers[0xd0]=(uint8_t)id;}
int i2c_write_blocking_until(i2c_inst_t*i,uint8_t address,const uint8_t*bytes,size_t n,bool nostop,absolute_time_t timeout){
 (void)i;(void)nostop;(void)timeout;
 if(address!=0x76||n<1||n>257u-bytes[0])return -1;
 selected_register=bytes[0];
 for(size_t j=1;j<n;j++)registers[selected_register++]=bytes[j];
 return (int)n;
}
int i2c_read_blocking_until(i2c_inst_t*i,uint8_t address,uint8_t*bytes,size_t n,bool nostop,absolute_time_t timeout){
 (void)i;(void)nostop;(void)timeout;
 if(address!=0x76||n>256u-selected_register)return -1;
 for(size_t j=0;j<n;j++)bytes[j]=registers[selected_register++];
 return (int)n;
}
