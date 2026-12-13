/* Scripted SNTP servers behind the socket service, and a system clock. No network I/O.
 * The server is chosen by the last byte of the address the request goes to (1 or 2). */
#include "nilframework_sockets.h"
#include "nilframework_socket_poll.h"
#include "nilframework_system.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
enum { SILENT, GOOD, WRONG_ORIGIN, REFUSAL, WRONG_PORT, SHORT, WRONG_MODE, NO_TIME, STALE_THEN_GOOD };
typedef struct {int used,packet,length,port,queued;uint8_t remote[4],data[48],next[48];} Peer;
static Peer peers[8];
static int behaviour[3],requests[3],errors,clock_fails,clock_writes;
static uint32_t seconds;
static int64_t ticks,clock_value;
void sntp_model_server(int server,int mode){behaviour[server]=mode;requests[server]=0;}
int sntp_model_requests(int server){return requests[server];}
void sntp_model_time(int value){seconds=(uint32_t)value;}
void sntp_model_clock_fails(int on){clock_fails=on;}
int sntp_model_clock_writes(void){return clock_writes;}
int64_t sntp_model_clock(void){return clock_value;}
int sntp_model_open(void){int n=0;for(int i=0;i<8;i++)n+=peers[i].used;return n;}
/* The scheduler's clock: five milliseconds a reading, to keep the simulated CPU's work short. */
int64_t hex_clock_ticks(void){return ticks+=50000;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms<0)return -1;ticks+=(int64_t)ms*10000;return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *time){(void)pin;(void)edge;(void)generation;(void)time;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t pin){(void)pin;return -1;}
static int owner(void *s){(void)s;return 1;}
static int clock_read(void *s,int64_t *t){(void)s;*t=clock_value;return 0;}
static int clock_write(void *s,int64_t t){(void)s;if(clock_fails)return SX_IO;clock_value=t;clock_writes++;return 0;}
static int reset_reason(void *s){(void)s;return 0;}
static const HexSystemOps system_ops={owner,clock_read,clock_write,0,0,0,reset_reason,0};
static void answer(uint8_t *d,const uint8_t *request,int stale){
 for(int i=0;i<48;i++)d[i]=0;
 d[0]=0x24;d[1]=2;
 for(int i=0;i<8;i++)d[24+i]=(uint8_t)(request[40+i]^(stale?0x55:0));
 d[40]=(uint8_t)(seconds>>24);d[41]=(uint8_t)(seconds>>16);d[42]=(uint8_t)(seconds>>8);d[43]=(uint8_t)seconds;d[44]=0x80;
}
static int open_socket(int family,int type,int protocol,uintptr_t *result){if(family!=2 || type!=2 || protocol!=17)errors++;for(int i=0;i<8;i++)if(!peers[i].used){peers[i]=(Peer){.used=1};*result=(uintptr_t)&peers[i];return 0;}return -10024;}
static int close_socket(uintptr_t h){((Peer*)h)->used=0;return 0;}
static int unused2(uintptr_t h,const uint8_t *a,int f,uint32_t s,int p){(void)h;(void)a;(void)f;(void)s;(void)p;errors++;return -10045;}
static int unused_io(uintptr_t h,const uint8_t *d,int c,int f,int t){(void)h;(void)d;(void)c;(void)f;(void)t;errors++;return -10045;}
static int unused_in(uintptr_t h,uint8_t *d,int c,int f,int t){(void)h;(void)d;(void)c;(void)f;(void)t;errors++;return -10045;}
static int send_to(uintptr_t h,const uint8_t *data,int count,int flags,const uint8_t *address,int family,uint32_t scope,int port,int timeout){
 Peer *p=(Peer*)h;(void)timeout;(void)scope;
 int server=address[3];
 if(flags || family!=2 || count!=48 || data[0]!=0x23 || port!=123 || address[0]!=192 || server<1 || server>2){errors++;return -10022;}
 for(int i=1;i<40;i++)if(data[i])errors++;
 requests[server]++;for(int i=0;i<4;i++)p->remote[i]=address[i];
 p->port=123;p->length=48;p->packet=1;p->queued=0;answer(p->data,data,0);
 switch(behaviour[server]){
  case SILENT:p->packet=0;break;
  case GOOD:break;
  case WRONG_ORIGIN:answer(p->data,data,1);break;
  case REFUSAL:p->data[1]=0;break;
  case WRONG_PORT:p->port=124;break;
  case SHORT:p->length=47;break;
  case WRONG_MODE:p->data[0]=0x23;break;
  case NO_TIME:p->data[0]=0xe4;break;
  case STALE_THEN_GOOD:answer(p->next,data,0);answer(p->data,data,1);p->queued=1;break;
 }
 return count;
}
static int receive_from(uintptr_t h,uint8_t *data,int count,int flags,uint8_t *address,int *family,uint32_t *scope,int *port,int timeout){
 Peer *p=(Peer*)h;(void)timeout;if(flags)return -10045;if(!p->packet){errors++;return -10060;}
 *family=2;*scope=0;*port=p->port;for(int i=0;i<4;i++)address[i]=p->remote[i];
 int n=count<p->length?count:p->length;for(int i=0;i<n;i++)data[i]=p->data[i];
 if(p->queued){p->queued=0;for(int i=0;i<48;i++)p->data[i]=p->next[i];}else p->packet=0;
 return n;
}
static int endpoint_socket(uintptr_t h,int remote,uint8_t *address,int *family,uint32_t *scope,int *port){(void)h;(void)remote;(void)address;(void)family;(void)scope;(void)port;errors++;return -10045;}
static int available_socket(uintptr_t h){Peer *p=(Peer*)h;return p->packet?p->length:0;}
static int shutdown_socket(uintptr_t h,int how){(void)h;(void)how;errors++;return -10045;}
static const HexSocketOps ops={open_socket,close_socket,unused2,unused2,unused_io,unused_in,send_to,receive_from,endpoint_socket,available_socket,shutdown_socket};
static int poll_socket(uintptr_t raw,int microseconds,int mode){Peer *p=(Peer*)raw;(void)microseconds;return mode==0?p->packet:mode==1;}
static const HexSocketPollOps poll_ops={poll_socket};
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];static int initialized;
void abort(void){__builtin_trap();}
int run_sntp(void){
 if(!initialized){
  HexSystemConfig system={1,&system_ops,0};
  if(hex_sockets_init(1,&ops)<0 || hex_socket_poll_init(1,&poll_ops)<0 || hex_system_init(&system)<0)return 1;
  initialized=1;
 }
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;
 int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;
 if(sntp_model_open())return 3;if(errors)return 4;
 if(context.roots || context.value_roots || context.handles || context.eh_frames)return 5;
 return ha_collect(&context)!=HA_OK?6:0;
}
