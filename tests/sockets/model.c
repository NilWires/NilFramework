#include "nilframework_socket_options.h"
#include "nilframework_sockets.h"
#include "nilframework_socket_server.h"
#include "nilframework_socket_poll.h"
#include "nilframework_socket_connect.h"
#include "nilframework_socket_multicast.h"
#include "nilframework_runtime.h"
#include <stdalign.h>
typedef struct {int used,family,type,connected,bound,port,remote_port,length,position,packet,eof,listening,server_side,sent,joined,connecting;uint32_t scope;uint8_t remote[16],data[16];} Peer;
static Peer peers[8];static int fault,errors,initialized;
void socket_model_fault(int n){fault=n;}
/* Socket waits run the scheduler: a clock that advances a millisecond a reading, no GPIO events. */
static int64_t ticks;
int64_t hex_clock_ticks(void){return ticks+=10000;}
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *time){(void)pin;(void)edge;(void)generation;(void)time;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t pin){(void)pin;return -1;}
static int last_poll_timeout,stepwise,stepwise_polls;
/* The connect that does not wait is offered only to the case that asks for it. */
void socket_model_stepwise(int on){stepwise=on;stepwise_polls=0;}
int socket_model_stepwise_polls(void){return stepwise_polls;}
int socket_model_poll_timeout(void){return last_poll_timeout;}
static int poll_socket(uintptr_t raw,int microseconds,int mode){
 Peer *p=(Peer *)raw;last_poll_timeout=microseconds;
 if(fault==9){fault=0;return -10050;}if(fault==10){fault=0;return 2;}
 /* A pending receive fault is something to read, as a reset or a timeout is for a real stack. */
 /* A connect in progress finishes after two more polls. */
 if(mode==1 && p->connecting>1){p->connecting--;stepwise_polls++;return 0;}
 return mode==0?(p->length>0 || p->packet || p->eof || p->listening || fault==1 || fault==4):mode==1?(p->connected || p->type==2 || p->connecting==1):0;
}
static int option_level,option_name,option_value,option_calls;
int socket_model_option(int field){return field==0?option_level:field==1?option_name:field==2?option_value:option_calls;}
static int set_boolean(uintptr_t raw,int level,int name,int value){
 Peer *p=(Peer *)raw;if(!p->used){errors++;return -10038;}
 option_level=level;option_name=name;option_value=value;option_calls++;
 if(fault==11){fault=0;return -10050;}if(fault==12){fault=0;return 1;}
 return 0;
}
static const HexSocketOptionOps option_ops={set_boolean};
int socket_model_options_reinit(void){return hex_socket_options_init(1,&option_ops);}
static const HexSocketPollOps poll_ops={poll_socket};
int socket_model_poll_reinit(void){return hex_socket_poll_init(1,&poll_ops);}
static void copy(uint8_t *d,const uint8_t *s,int n){for(int i=0;i<n;i++)d[i]=s[i];}
static int open_socket(int family,int type,int protocol,uintptr_t *result){(void)protocol;for(int i=0;i<8;i++)if(!peers[i].used){peers[i]=(Peer){.used=1,.family=family,.type=type,.port=40000+i};*result=(uintptr_t)&peers[i];return 0;}return -10024;}
static int close_socket(uintptr_t h){Peer *p=(Peer*)h;if(fault==6)return -10055;if(fault==2){fault=0;return -10055;}p->used=0;return 0;}
static int bind_socket(uintptr_t h,const uint8_t *address,int family,uint32_t scope,int port){(void)address;(void)family;(void)scope;Peer *p=(Peer*)h;p->bound=1;p->port=port;return 0;}
static int connect_socket(uintptr_t h,const uint8_t *address,int family,uint32_t scope,int port){Peer *p=(Peer*)h;if(fault==5){fault=0;return -10061;}copy(p->remote,address,family==2?4:16);p->scope=scope;p->remote_port=port;p->connected=1;return 0;}
static int connect_begin(uintptr_t h,const uint8_t *address,int family,uint32_t scope,int port){Peer *p=(Peer*)h;if(!stepwise)return -6;if(fault==5){fault=0;return -10061;}copy(p->remote,address,family==2?4:16);p->scope=scope;p->remote_port=port;p->connecting=3;return 1;}
static int connect_finish(uintptr_t h){Peer *p=(Peer*)h;if(p->connecting!=1){if(!p->connecting)errors++;return 1;}p->connecting=0;if(fault==13){fault=0;return -10060;}p->connected=1;return 0;}
static const HexSocketConnectOps connect_ops={connect_begin,connect_finish};
static int send_socket(uintptr_t h,const uint8_t *data,int count,int flags,int timeout){Peer *p=(Peer*)h;(void)timeout;if(flags)return -10045;if(!p->connected)return -10057;
 int n=count>2?2:count;for(int i=0;i<n;i++){if(p->server_side){if(p->sent>=4 || data[i]!=(uint8_t)(9-p->sent))errors++;}else if(p->sent>=3 || data[i]!=(uint8_t)(p->sent+1))errors++;p->sent++;}
 if(!p->server_side && p->sent==3){p->data[0]=9;p->data[1]=8;p->data[2]=7;p->data[3]=6;p->length=4;p->position=0;p->eof=1;}return n;
}
static int receive_socket(uintptr_t h,uint8_t *data,int count,int flags,int timeout){Peer *p=(Peer*)h;if(fault==1){fault=0;return count+1;}if(fault==4){fault=0;return -10060;}if(flags && flags!=2)return -10045;
 if(!p->length){if(p->eof)return 0;if(timeout<=0)errors++;return -10060;}int n=count;if(n>p->length)n=p->length;if(n>2)n=2;copy(data,p->data+p->position,n);if(flags!=2){p->position+=n;p->length-=n;}return n;
}
static int send_to(uintptr_t h,const uint8_t *data,int count,int flags,const uint8_t *address,int family,uint32_t scope,int port,int timeout){Peer *p=(Peer*)h;(void)timeout;if(flags)return -10045;if(count!=0 && (count!=3 || data[0]!=4 || data[1]!=5 || data[2]!=6)){errors++;return -10022;}p->packet=1;p->position=0;p->length=count;p->remote_port=port;p->scope=scope;copy(p->remote,address,family==2?4:16);p->data[0]=6;p->data[1]=5;p->data[2]=4;return count;}
static int receive_from(uintptr_t h,uint8_t *data,int count,int flags,uint8_t *address,int *family,uint32_t *scope,int *port,int timeout){Peer *p=(Peer*)h;if(!p->packet){if(timeout<=0)errors++;return -10060;}if(flags && flags!=2)return -10045;*family=p->family;*scope=p->scope;*port=p->remote_port;copy(address,p->remote,p->family==2?4:16);int n=count<p->length?count:p->length;copy(data,p->data,n);if(flags!=2){p->packet=0;p->length=0;}return n;}
static int endpoint_socket(uintptr_t h,int remote,uint8_t *address,int *family,uint32_t *scope,int *port){Peer *p=(Peer*)h;*family=p->family;*scope=remote?p->scope:0;*port=remote?p->remote_port:p->port;if(remote)copy(address,p->remote,p->family==2?4:16);else{for(int i=0;i<16;i++)address[i]=0;if(p->family==2){address[0]=192;address[1]=0;address[2]=2;address[3]=10;}else{address[0]=0x20;address[1]=1;address[2]=0x0d;address[3]=0xb8;address[15]=0x10;}}return 0;}
static int available_socket(uintptr_t h){return ((Peer*)h)->length;}
static int shutdown_socket(uintptr_t h,int how){(void)how;((Peer*)h)->connected=0;return 0;}
static const HexSocketOps ops={open_socket,close_socket,bind_socket,connect_socket,send_socket,receive_socket,send_to,receive_from,endpoint_socket,available_socket,shutdown_socket};
static int listen_socket(uintptr_t raw,int backlog){(void)backlog;Peer *p=(Peer*)raw;if(!p->bound || p->type!=1)return -10022;p->listening=1;return 0;}
static int accept_socket(uintptr_t raw,int timeout,uintptr_t *result){Peer *p=(Peer*)raw;if(!p->listening)return -10022;if(fault==7){fault=0;if(timeout<=0)errors++;return -10060;}
 int e=open_socket(p->family,1,6,result);if(e<0)return e;Peer *child=(Peer*)*result;child->server_side=1;child->connected=1;child->port=p->port;child->remote_port=30000;child->length=3;child->eof=1;child->data[0]=1;child->data[1]=2;child->data[2]=3;
 if(p->family==2){child->remote[0]=127;child->remote[3]=2;}else{child->remote[0]=0xfe;child->remote[1]=0x80;child->remote[15]=2;child->scope=9;}return 0;
}
static const HexSocketServerOps server_ops={listen_socket,accept_socket};
static int multicast_socket(uintptr_t raw,int join,const uint8_t *group,int family,uint32_t scope){Peer *p=(Peer*)raw;if(family!=p->family || p->type!=2 || (family==2 && (group[0]!=239 || scope)) || (family==23 && (group[0]!=255 || scope!=9)))errors++;if(fault==8){fault=0;return -10050;}if(join && p->joined)return -10048;if(!join && !p->joined)return -10049;p->joined=join;return 0;}
static const HexSocketMulticastOps multicast_ops={multicast_socket};
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
void abort(void){__builtin_trap();}
int run_sockets(void){
#ifndef SOCKET_MODEL_UNAVAILABLE
 (void)multicast_ops;(void)poll_ops;(void)option_ops;(void)connect_ops;
 if(!initialized){
#ifdef SOCKET_MODEL_LWIP
  (void)ops;(void)server_ops;(void)multicast_ops;(void)poll_ops;(void)option_ops;(void)connect_ops;if(hex_esp32_sockets_init()<0)return 1;
#else
  if(hex_sockets_init(1,&ops)<0 || hex_socket_server_init(1,&server_ops)<0
#ifndef SOCKET_MULTICAST_DISABLED
 || hex_socket_multicast_init(1,&multicast_ops)<0
#endif
)return 1;
#endif
#if !defined(SOCKET_MODEL_LWIP) && !defined(SOCKET_POLL_DISABLED)
  if(hex_socket_poll_init(2,&poll_ops)!=-10022 || hex_socket_poll_init(1,NULL)!=-10022 || hex_socket_poll_init(1,&poll_ops)<0)return 1;
  if(hex_socket_connect_init(2,&connect_ops)!=-10022 || hex_socket_connect_init(1,NULL)!=-10022 || hex_socket_connect_init(1,&connect_ops)<0)return 1;
#endif
#if !defined(SOCKET_MODEL_LWIP) && !defined(SOCKET_OPTIONS_DISABLED)
  if(hex_socket_options_init(2,&option_ops)!=-10022 || hex_socket_options_init(1,NULL)!=-10022 || hex_socket_options_init(1,&option_ops)<0)return 1;
#endif
  initialized=1;
 }
#else
 (void)ops;(void)server_ops;(void)multicast_ops;(void)poll_ops;(void)option_ops;(void)connect_ops;(void)initialized;
#endif
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;
 for(int j=0;j<3;j++){
  int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;
  for(int i=0;i<8;i++)if(peers[i].used)return 3;if(errors || fault)return 4;
  if(context.roots || context.value_roots || context.handles || context.eh_frames)return 5;
  if(ha_collect(&context)!=HA_OK)return 6;HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)return 7;if(j && baseline!=stats.allocated_payload_bytes)return 8;baseline=stats.allocated_payload_bytes;
 }
 context.statics=NULL;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 9;return 0;
}
