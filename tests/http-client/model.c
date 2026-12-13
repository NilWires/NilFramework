#include "nilframework_runtime.h"
#include "nilframework_sockets.h"
#include "nilframework_socket_poll.h"
#include "nilframework_socket_options.h"
#include <stdalign.h>
static int used,connected,errors,opens,closes,option_bits,request_length,position;
static unsigned char request[2048];
static const unsigned char reply[]="HTTP/1.1 200 OK\r\nContent-Length: 11\r\nConnection: close\r\n\r\nhello world";
static int ready;
int64_t hex_clock_ticks(void){return 0;}
/* Socket waits run the scheduler; this model has no GPIO events. */
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *time){(void)pin;(void)edge;(void)generation;(void)time;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t pin){(void)pin;return -1;}
static int open_peer(int family,int type,int protocol,uintptr_t *value){if(used || family!=2 || type!=1 || protocol!=6){errors++;return -10022;}used=1;connected=0;request_length=position=0;option_bits=0;opens++;*value=1;return 0;}
static int close_peer(uintptr_t value){if(value!=1 || !used){errors++;return -10038;}used=connected=0;closes++;return 0;}
static int bind_peer(uintptr_t x,const uint8_t *a,int f,uint32_t scope,int port){(void)x;(void)a;(void)f;(void)scope;(void)port;return -10045;}
static int connect_peer(uintptr_t value,const uint8_t *address,int family,uint32_t scope,int port){if(value!=1 || family!=2 || scope || port!=80 || address[0]!=127 || address[3]!=1){errors++;return -10022;}connected=1;return 0;}
static int send_peer(uintptr_t value,const uint8_t *data,int count,int flags,int timeout){(void)timeout;if(value!=1 || !connected || flags || request_length+count>2048){errors++;return -10022;}int n=count>17?17:count;for(int i=0;i<n;i++)request[request_length++]=data[i];return n;}
static int receive_peer(uintptr_t value,uint8_t *data,int count,int flags,int timeout){(void)timeout;if(value!=1 || !connected || flags || request_length<4){errors++;return -10022;}int left=(int)sizeof(reply)-1-position;int n=count<left?count:left;if(n>7)n=7;for(int i=0;i<n;i++)data[i]=reply[position++];return n;}
static int send_to(uintptr_t x,const uint8_t*d,int n,int fl,const uint8_t*a,int f,uint32_t sc,int po,int to){(void)x;(void)d;(void)n;(void)fl;(void)a;(void)f;(void)sc;(void)po;(void)to;return -10045;}
static int receive_from(uintptr_t x,uint8_t*d,int n,int fl,uint8_t*a,int*f,uint32_t*sc,int*po,int to){(void)x;(void)d;(void)n;(void)fl;(void)a;(void)f;(void)sc;(void)po;(void)to;return -10045;}
static int endpoint(uintptr_t x,int remote,uint8_t*a,int*f,uint32_t*sc,int*po){(void)x;(void)remote;for(int i=0;i<16;i++)a[i]=0;a[0]=127;a[3]=1;*f=2;*sc=0;*po=80;return 0;}
static int available(uintptr_t x){(void)x;return (int)sizeof(reply)-1-position;}
static int shutdown_peer(uintptr_t x,int how){(void)x;(void)how;return 0;}
static int poll_peer(uintptr_t x,int micro,int mode){(void)x;(void)micro;return mode==0?position<(int)sizeof(reply)-1:mode==1;}
static int option_peer(uintptr_t x,int level,int name,int value){if(x!=1 || !used){errors++;return -10038;}if(level==65535 && name==4 && value==1)option_bits|=1;else if(level==65535 && name==8 && value==0)option_bits|=2;else if(level==6 && name==1 && value==1)option_bits|=4;else errors++;return 0;}
static HaContext context;alignas(max_align_t)static uint8_t arena[262144];extern int32_t ha_entry(HaContext*);
uint16_t task_test_error[128];void abort(void){__builtin_trap();}
int run_http(void){
 if(!ready){HexSocketOps ops={open_peer,close_peer,bind_peer,connect_peer,send_peer,receive_peer,send_to,receive_from,endpoint,available,shutdown_peer};HexSocketPollOps poll={poll_peer};HexSocketOptionOps options={option_peer};if(hex_sockets_init(1,&ops) || hex_socket_poll_init(1,&poll) || hex_socket_options_init(1,&options))return 1;ready=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;int n=ha_entry(&context);
 if(context.pending_exception){HaSequence *message=(HaSequence*)ha_exception_message(&context,context.pending_exception);if(message){const uint16_t *s=(const uint16_t*)(message+1);for(int i=0;i<message->length && i<127;i++)task_test_error[i]=s[i];}return 10000+ha_exception_kind(&context);}
 if(n!=255)return n+1000;const char prefix[]="GET /test HTTP/1.1\r\n";for(unsigned i=0;i<sizeof(prefix)-1;i++)if(request[i]!=(unsigned char)prefix[i])return 3;
 if(used || errors || opens!=closes || option_bits!=7 || context.roots || context.value_roots || context.handles)return 4;
 context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 5;return 0;
}
