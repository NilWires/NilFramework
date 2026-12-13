#define i2c_write_blocking_until fixture_i2c_write
#define i2c_read_blocking_until fixture_i2c_read
#include "../analog/board.c"
#undef i2c_write_blocking_until
#undef i2c_read_blocking_until
static unsigned lengths[40],packet_count;
static uint8_t packets[40][2060];
void ssd_reset(void){packet_count=0;}
int ssd_count(void){return (int)packet_count;}
int ssd_length(int frame){return frame>=0 && (unsigned)frame<packet_count?(int)lengths[frame]:-1;}
int ssd_byte(int frame,int index){return frame>=0 && (unsigned)frame<packet_count && index>=0 && (unsigned)index<lengths[frame]?packets[frame][index]:-1;}
int i2c_write_blocking_until(i2c_inst_t *i,uint8_t address,const uint8_t *bytes,size_t n,bool nostop,absolute_time_t timeout){
 (void)i;(void)nostop;(void)timeout;
 if(address!=0x3c || packet_count>=40 || n>2060)return -1;
 lengths[packet_count]=(unsigned)n;for(size_t k=0;k<n;k++)packets[packet_count][k]=bytes[k];packet_count++;return (int)n;
}
int i2c_read_blocking_until(i2c_inst_t *i,uint8_t address,uint8_t *bytes,size_t n,bool nostop,absolute_time_t timeout){
 (void)i;(void)address;(void)bytes;(void)n;(void)nostop;(void)timeout;return -1;
}
