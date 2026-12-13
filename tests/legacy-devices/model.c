#include "nilframework_port.h"
#include "nilframework_runtime.h"
#include "sdk_model.h"
#include <stdalign.h>
static int transfers,last_bits,last_first,spi_token,i2c_token,peer_errors;
#if LEGACY_DRIVER == 2
static int register_pointer;
#endif
extern int32_t legacy_core_spi_open(int32_t,int32_t,int32_t,int32_t,int32_t,int32_t,int32_t,int32_t);
extern int32_t legacy_core_i2c_open(int32_t,int32_t,int32_t);
int32_t hex_spi_open(int32_t b,int32_t cs,int32_t clock,int32_t mode,int32_t flow,int32_t bits,int32_t active,int32_t config){int n=legacy_core_spi_open(b,cs,clock,mode,flow,bits,active,config);if(n>0)spi_token=n;return n;}
int32_t hex_i2c_open(int32_t b,int32_t address,int32_t speed){int n=legacy_core_i2c_open(b,address,speed);if(n>0)i2c_token=n;return n;}
esp_err_t legacy_spi_transmit(void *handle,spi_transaction_t *transaction){transfers++;last_bits=(int)transaction->length;last_first=transaction->length?((const uint8_t*)transaction->tx_buffer)[0]:-1;
#if LEGACY_DRIVER == 1
 const uint8_t *w=transaction->tx_buffer;uint8_t *r=transaction->rx_buffer;
 if(last_first==0x60 && last_bits==48){if(w[1]!=15 || w[2] || w[3] || w[4] || w[5]!=0x15)peer_errors++;}
 else if(last_first==0x8F && last_bits==16 && r){r[0]=0;r[1]=0xD4;}
 else if(last_first==0xE8 && last_bits==56 && r){const uint8_t xyz[]={0xE8,3,0x30,0xF8,0xB8,0x0B};r[0]=0;for(int i=0;i<6;i++)r[i+1]=xyz[i];}
 else peer_errors++;
 (void)handle;return 0;
#else
 return spi_device_transmit(handle,transaction);
#endif
}
int legacy_i2c_transmit(void *h,const uint8_t *w,size_t n,int t){
#if LEGACY_DRIVER == 2
 if(*(int*)h!=0x68 || n!=1 || w[0]>64)peer_errors++;register_pointer=w[0];(void)t;return 0;
#else
 return i2c_master_transmit(h,w,n,t);
#endif
}
int legacy_i2c_receive(void *h,uint8_t *r,size_t n,int t){
#if LEGACY_DRIVER == 2
 static const uint8_t registers[65]={[0]=1,[1]=2,[2]=3,[3]=4,[4]=5,[5]=6,[6]=1,[7]=9,[8]=1,[9]=1,[10]=2,[11]=0,[12]=2,[13]=6,[14]=5,[15]=2,[16]=3,[17]=0,[22]='N',[24]=2,[25]=1,[26]=1,[27]=5,[32]='W',[44]=1,[45]=2,[46]=3,[47]=5,[53]=4,[54]=5,[55]=6,[63]=0x8C,[64]=23};
 if(*(int*)h!=0x68 || n!=1 || register_pointer>64){peer_errors++;return -1;}r[0]=registers[register_pointer];(void)t;return 0;
#else
 return i2c_master_receive(h,r,n,t);
#endif
}
void legacy_model_fault(int value){fail_next=value;}
void legacy_model_edge(int pin,int value){model_gpio_raise(pin,value);}
int legacy_model_spi_info(int field){return field==0?transfers:field==1?last_bits:last_first;}
int hex_board_spi_slot(int bus){return (bus==1 || bus==5)?0:-1;}int hex_board_i2c_slot(int bus){return bus==1?0:-1;}
static int setup(void){HxPortConfig c={.pin_count=40,.allowed={UINT32_MAX,255},.timeout_ms=10};c.spi[0]=(HxSpiBus){.sck=4,.mosi=5,.miso=6};c.spi[1]=(HxSpiBus){.sck=-1,.mosi=-1,.miso=-1};c.i2c[0]=(HxI2cBus){.sda=8,.scl=9,.speed=1};c.i2c[1]=(HxI2cBus){.sda=-1,.scl=-1};return hex_port_init(&c);}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
uint16_t task_test_error[128];
void abort(void){__builtin_trap();}
int run_legacy(void){if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 1;context.stress_gc=1;size_t baseline=0;
#ifdef LEGACY_DRIVER
 if(setup()<0)return 2;
#endif
 for(int i=0;i<3;i++){
#ifndef LEGACY_DRIVER
 if(setup()<0)return 2;
#endif
 int n=ha_entry(&context);if(context.pending_exception){HaSequence *message=(HaSequence*)ha_exception_message(&context,context.pending_exception);for(int c=0;message && c<message->length && c<127;c++)task_test_error[c]=((uint16_t*)(message+1))[c];return 10000+ha_exception_kind(&context);}if(n!=255)return 1000+n;
#ifndef LEGACY_DRIVER
 if(hex_port_deinit()<0)return 3;
#endif
 if(fail_next || peer_errors || context.roots || context.value_roots || context.handles || context.eh_frames)return 3;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 4;if(i && baseline!=stats.allocated_payload_bytes)return 5;baseline=stats.allocated_payload_bytes;}
#ifdef LEGACY_DRIVER
 // Explicit harness cleanup: original drivers do not expose IDisposable.
 if((spi_token>0 && hex_spi_close(spi_token)<0) || (i2c_token>0 && hex_i2c_close(i2c_token)<0) || hex_port_deinit()<0)return 7;
 spi_token=i2c_token=0;
#endif
 context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 6;return 0;}
