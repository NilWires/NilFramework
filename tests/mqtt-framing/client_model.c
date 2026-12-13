#include "nilframework_runtime.h"
#include "nilframework_sockets.h"
#include "nilframework_socket_poll.h"
#include "nilframework_dns.h"
#include <stdalign.h>
static int used,connected,position,length,eof,errors,opens,closes;
static uint8_t wire[4096],tx[4096];static int tx_length,connects,subscribes,publishes,pings;static int64_t ticks;
int64_t hex_clock_ticks(void){return ticks;}
void mqtt_receive_advance(int32_t milliseconds){if(milliseconds<0){errors++;return;}ticks+=(int64_t)milliseconds*10000;}
static void enqueue(const uint8_t *data,int n){if(length-position+n>4096){errors++;return;}if(position){for(int i=position;i<length;i++)wire[i-position]=wire[i];length-=position;position=0;}for(int i=0;i<n;i++)wire[length++]=data[i];}
static int lookup(const char *host,HexResolvedAddress *out,int capacity){(void)host;if(capacity<1)return -10022;out[0]=(HexResolvedAddress){.family=2,.address={127,0,0,1}};return 1;}
static void packet(void){
 int type=tx[0]>>4;int offset=1,multiplier=1,size=0;do{size+=(tx[offset]&127)*multiplier;multiplier*=128;}while(tx[offset++]&128);
 if(type==1){uint8_t reply[]={0x20,2,0,0};connects++;enqueue(reply,4);}
 else if(type==8){uint8_t reply[]={0x90,3,tx[offset],tx[offset+1],0};subscribes++;enqueue(reply,5);uint8_t publish[]={0x30,15,0,8,'m','o','d','e','l','/','i','n','h','e','l','l','o'};enqueue(publish,17);}
 else if(type==3){int topic=(tx[offset]<<8)|tx[offset+1];int id=offset+2+topic;publishes++;if(((tx[0]>>1)&3)==1){uint8_t reply[]={0x40,2,tx[id],tx[id+1]};enqueue(reply,4);}}
 else if(type==12){uint8_t reply[]={0xd0,0};pings++;enqueue(reply,2);}
 else if(type!=14)errors++;
}
static int open_peer(int family,int type,int protocol,uintptr_t *out){if(used || family!=2 || type!=1 || protocol!=6){errors++;return -10022;}used=1;connected=position=length=eof=tx_length=0;opens++;*out=1;return 0;}
static int close_peer(uintptr_t value){if(value!=1 || !used){errors++;return -10038;}used=connected=0;closes++;return 0;}
static int bind_peer(uintptr_t x,const uint8_t *a,int f,uint32_t s,int p){(void)x;(void)a;(void)f;(void)s;(void)p;return -10045;}
static int connect_peer(uintptr_t x,const uint8_t *a,int f,uint32_t s,int p){if(x!=1 || !used || f!=2 || s || p!=1883 || a[0]!=127 || a[3]!=1){errors++;return -10022;}connected=1;return 0;}
static int send_peer(uintptr_t x,const uint8_t *d,int n,int f,int t){(void)t;if(x!=1 || !connected || f || n<=0){errors++;return -10022;}if(n>3)n=3;for(int i=0;i<n;i++){if(tx_length>=4096){errors++;return -10022;}tx[tx_length++]=d[i];int end=1,m=1,size=0,done=0;while(end<tx_length && end<=4){int v=tx[end++];size+=(v&127)*m;m*=128;if(!(v&128)){done=1;break;}}if(done && tx_length==end+size){packet();tx_length=0;}}return n;}
static int receive_peer(uintptr_t x,uint8_t *d,int n,int flags,int timeout){(void)timeout;if(x!=1 || !connected || flags || n<=0){errors++;return -10022;}int left=length-position;if(!left)return eof?0:-10060;if(n>left)n=left;if(n>3)n=3;for(int i=0;i<n;i++)d[i]=wire[position++];return n;}
static int send_to(uintptr_t x,const uint8_t*d,int n,int fl,const uint8_t*a,int f,uint32_t s,int p,int t){(void)x;(void)d;(void)n;(void)fl;(void)a;(void)f;(void)s;(void)p;(void)t;return -10045;}
static int receive_from(uintptr_t x,uint8_t*d,int n,int fl,uint8_t*a,int*f,uint32_t*s,int*p,int t){(void)x;(void)d;(void)n;(void)fl;(void)a;(void)f;(void)s;(void)p;(void)t;return -10045;}
static int endpoint(uintptr_t x,int r,uint8_t*a,int*f,uint32_t*s,int*p){(void)x;(void)r;for(int i=0;i<16;i++)a[i]=0;a[0]=127;a[3]=1;*f=2;*s=0;*p=1883;return 0;}
static int available(uintptr_t x){if(x!=1 || !used){errors++;return -10038;}return length-position;}
static int shutdown_peer(uintptr_t x,int how){(void)x;(void)how;return -10045;}
static int poll_peer(uintptr_t x,int micro,int mode){if(x!=1 || !used || micro<0 || mode!=0){errors++;return -10022;}return length>position || eof;}
int32_t hex_thread_sleep_ms(int32_t milliseconds){mqtt_receive_advance(milliseconds);return milliseconds<0?-1:0;}
int32_t hex_gpio_irq_poll_timed(int32_t*p,int32_t*e,int32_t*g,int64_t*t){(void)p;(void)e;(void)g;(void)t;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}int32_t hex_gpio_count(void){return 48;}int32_t hex_gpio_close(int32_t p){(void)p;return -1;}
void abort(void){__builtin_trap();}
static HaContext context;alignas(max_align_t)static uint8_t arena[196608];extern int32_t ha_entry(HaContext*);
int run_mqtt_client(void){
 static int initialized;
 if(!initialized){HexSocketOps ops={open_peer,close_peer,bind_peer,connect_peer,send_peer,receive_peer,send_to,receive_from,endpoint,available,shutdown_peer};HexSocketPollOps poll={poll_peer};if(hex_sockets_init(1,&ops) || hex_socket_poll_init(1,&poll) || hex_dns_init(1,&(HexDnsOps){lookup}))return 1;initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;
 for(int i=0;i<3;i++){int result=ha_entry(&context);if(result!=255 || context.pending_exception)return 1000+result;if(used || errors || opens!=closes || context.roots || context.value_roots || context.handles || context.eh_frames || tx_length || connects!=opens || subscribes!=opens || publishes!=opens || pings<opens || ha_collect(&context)!=HA_OK)return 3;}
 context.statics=NULL;HaHeapStats stats;return ha_collect(&context)==HA_OK && ha_heap_stats(&context,&stats)==HA_OK && stats.objects==stats.literal_objects?0:4;
}
