#include "nilframework_runtime.h"
#include "nilframework_sockets.h"
#include "nilframework_dns.h"
#include "nilframework_netif.h"
#include <stdalign.h>
static int opened,connected,sent,received,closed,errors,initialized;
volatile int udp_peer_packets,udp_peer_errors,udp_peer_finished,udp_peer_exception;static int64_t ticks;
static void copy(uint8_t *d,const uint8_t *s,int n){for(int i=0;i<n;i++)d[i]=s[i];}
static int open_socket(int f,int t,int p,uintptr_t *h){if(opened || f!=2 || !((t==1 && p==6) || (t==2 && p==17)))errors++;opened=1;*h=1;return 0;}
static int close_socket(uintptr_t h){if(h!=1 || !opened)errors++;opened=0;closed++;return 0;}
static int connect_socket(uintptr_t h,const uint8_t *a,int f,uint32_t scope,int port){if(h!=1 || !opened || f!=2 || scope || port!=17 || a[0]!=192 || a[3]!=20)errors++;connected++;return 0;}
static int send_socket(uintptr_t h,const uint8_t *b,int n,int flags,int timeout){(void)timeout;if(h!=1 || !connected || flags || n!=1 || b[0]!=' ')errors++;sent++;return n;}
static int receive_socket(uintptr_t h,uint8_t *b,int n,int flags,int timeout){(void)timeout;const char response[]="HTTP/1.0 200 OK\r\nContent-Length: 2\r\n\r\nOK";int size=(int)sizeof(response)-1;if(h!=1 || !sent || n!=1024 || flags || size!=40)errors++;copy(b,(const uint8_t*)response,size);received++;return size;}
static int bind_socket(uintptr_t h,const uint8_t *a,int f,uint32_t scope,int port){if(h!=1 || f!=2 || scope || port!=7 || a[0] || a[1] || a[2] || a[3])errors++;return 0;}
__attribute__((noinline)) void udp_peer_boundary(void){__asm__ volatile("" ::: "memory");}
static int send_to(uintptr_t h,const uint8_t *b,int n,int flags,const uint8_t *a,int f,uint32_t scope,int port,int timeout){(void)timeout;if(h!=1 || n!=1024 || flags || f!=2 || scope || port!=45678 || a[0]!=198 || a[1]!=51 || a[2]!=100 || a[3]!=21)errors++;else for(int i=0;i<n;i++)if(b[i]!=(uint8_t)(i<3?'A'+udp_peer_packets:0))errors++;udp_peer_packets++;udp_peer_errors=errors;if(udp_peer_packets==3)udp_peer_boundary();return n;}
static int receive_from(uintptr_t h,uint8_t *b,int n,int flags,uint8_t *a,int *f,uint32_t *scope,int *port,int timeout){if(h!=1 || n!=1024 || flags || timeout!=5000 || sent!=udp_peer_packets+1)errors++;const char quote[]="A deterministic quote.";copy(b,(const uint8_t*)quote,(int)sizeof(quote)-1);*f=2;*scope=0;*port=17;a[0]=192;a[1]=0;a[2]=2;a[3]=20;received++;udp_peer_packets++;udp_peer_errors=errors;if(udp_peer_packets==3)udp_peer_boundary();return (int)sizeof(quote)-1;}
static int endpoint(uintptr_t h,int remote,uint8_t *a,int *f,uint32_t *scope,int *port){if(h!=1 || remote)errors++;*f=2;*scope=0;*port=40000;a[0]=192;a[1]=0;a[2]=2;a[3]=10;return 0;}
static int available(uintptr_t h){(void)h;return 0;}
static int shutdown_socket(uintptr_t h,int how){(void)h;(void)how;return 0;}
static int lookup(const char *name,HexResolvedAddress *out,int capacity){const char expected[]="djxmmx.net";for(unsigned i=0;i<sizeof(expected);i++)if(name[i]!=expected[i]){errors++;return -11001;}if(capacity<1)return -10014;out[0]=(HexResolvedAddress){.family=2,.address={192,0,2,20}};return 1;}
static int count(void){return 1;}
static int read_info(int i,HexNetifInfo *out){if(i!=0)errors++;*out=(HexNetifInfo){.type=6,.flags=7,.address={192,0,2,10}};return 0;}
int64_t hex_clock_ticks(void){return ticks;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms<0)return -1;ticks+=(int64_t)ms*10000;return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *p,int32_t *e,int32_t *g,int64_t *t){(void)p;(void)e;(void)g;(void)t;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t p){(void)p;return -1;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[131072];
void abort(void){__builtin_trap();}
int run_quote(void){if(!initialized){HexSocketOps ops={open_socket,close_socket,bind_socket,connect_socket,send_socket,receive_socket,send_to,receive_from,endpoint,available,shutdown_socket};HexDnsOps dns={lookup};HexNetifOps netif={count,read_info,0};if(hex_sockets_init(1,&ops) || hex_dns_init(1,&dns) || hex_netif_init(1,&netif))return 1;initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;
 int n=ha_entry(&context);udp_peer_finished=1;udp_peer_exception=context.pending_exception!=0;return n;
}
