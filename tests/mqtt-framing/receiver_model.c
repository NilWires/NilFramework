#include "nilframework_runtime.h"
#include "nilframework_sockets.h"
#include "nilframework_socket_poll.h"
#include <stdalign.h>
static int used,connected,position,length,eof,errors,opens,closes;
static uint8_t wire[16];static int64_t ticks;
int64_t hex_clock_ticks(void){return ticks;}
void mqtt_receive_advance(int32_t milliseconds){if(milliseconds<0){errors++;return;}ticks+=(int64_t)milliseconds*10000;}
void mqtt_receive_mode(int32_t mode){
 position=length=eof=0;
 if(!used){errors++;return;}
 if(mode==1){uint8_t input[]={0xd0,0,0x20,2,0,0};for(int i=0;i<6;i++)wire[i]=input[i];length=6;}
 else if(mode==2){wire[0]=0x30;wire[1]=3;wire[2]=0xaa;length=3;}
 else if(mode==3){wire[0]=0xbb;wire[1]=0xcc;length=2;}
 else if(mode==4)eof=1;
 else if(mode==5){wire[0]=0x30;wire[1]=0x80;wire[2]=0;length=3;}
 else if(mode!=6)errors++;
}
static int open_peer(int family,int type,int protocol,uintptr_t *out){if(used || family!=2 || type!=1 || protocol!=6){errors++;return -10022;}used=1;connected=position=length=eof=0;opens++;*out=1;return 0;}
static int close_peer(uintptr_t value){if(value!=1 || !used){errors++;return -10038;}used=connected=0;closes++;return 0;}
static int bind_peer(uintptr_t x,const uint8_t *a,int f,uint32_t s,int p){(void)x;(void)a;(void)f;(void)s;(void)p;return -10045;}
static int connect_peer(uintptr_t x,const uint8_t *a,int f,uint32_t s,int p){if(x!=1 || !used || f!=2 || s || p!=1883 || a[0]!=127 || a[3]!=1){errors++;return -10022;}connected=1;return 0;}
static int send_peer(uintptr_t x,const uint8_t *d,int n,int f,int t){(void)x;(void)d;(void)n;(void)f;(void)t;errors++;return -10045;}
static int receive_peer(uintptr_t x,uint8_t *d,int n,int flags,int timeout){(void)timeout;if(x!=1 || !connected || flags || n<=0){errors++;return -10022;}int left=length-position;if(!left)return eof?0:-10060;if(n>left)n=left;if(n>3)n=3;for(int i=0;i<n;i++)d[i]=wire[position++];return n;}
static int send_to(uintptr_t x,const uint8_t*d,int n,int fl,const uint8_t*a,int f,uint32_t s,int p,int t){(void)x;(void)d;(void)n;(void)fl;(void)a;(void)f;(void)s;(void)p;(void)t;return -10045;}
static int receive_from(uintptr_t x,uint8_t*d,int n,int fl,uint8_t*a,int*f,uint32_t*s,int*p,int t){(void)x;(void)d;(void)n;(void)fl;(void)a;(void)f;(void)s;(void)p;(void)t;return -10045;}
static int endpoint(uintptr_t x,int r,uint8_t*a,int*f,uint32_t*s,int*p){(void)x;(void)r;for(int i=0;i<16;i++)a[i]=0;a[0]=127;a[3]=1;*f=2;*s=0;*p=1883;return 0;}
static int available(uintptr_t x){if(x!=1 || !used){errors++;return -10038;}return length-position;}
static int shutdown_peer(uintptr_t x,int how){(void)x;(void)how;return -10045;}
static int poll_peer(uintptr_t x,int micro,int mode){if(x!=1 || !used || micro!=0 || mode!=0){errors++;return -10022;}return length>position || eof;}
int32_t hex_thread_sleep_ms(int32_t milliseconds){mqtt_receive_advance(milliseconds);return milliseconds<0?-1:0;}
int32_t hex_gpio_irq_poll_timed(int32_t*p,int32_t*e,int32_t*g,int64_t*t){(void)p;(void)e;(void)g;(void)t;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}int32_t hex_gpio_count(void){return 48;}int32_t hex_gpio_close(int32_t p){(void)p;return -1;}
void abort(void){__builtin_trap();}
static HaContext context;alignas(max_align_t)static uint8_t arena[196608];extern int32_t ha_entry(HaContext*);
int run_mqtt_receiver(void){
 static int initialized;
 if(!initialized){HexSocketOps ops={open_peer,close_peer,bind_peer,connect_peer,send_peer,receive_peer,send_to,receive_from,endpoint,available,shutdown_peer};HexSocketPollOps poll={poll_peer};if(hex_sockets_init(1,&ops) || hex_socket_poll_init(1,&poll))return 1;initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;
 for(int i=0;i<3;i++){int result=ha_entry(&context);if(result!=255 || context.pending_exception)return 1000+result;if(used || errors || opens!=closes || context.roots || context.value_roots || context.handles || context.eh_frames || ha_collect(&context)!=HA_OK)return 3;}
 context.statics=NULL;HaHeapStats stats;return ha_collect(&context)==HA_OK && ha_heap_stats(&context,&stats)==HA_OK && stats.objects==stats.literal_objects?0:4;
}
