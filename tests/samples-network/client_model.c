#include "nilframework_runtime.h"
#include "nilframework_sockets.h"
#include "nilframework_dns.h"
#include "nilframework_netif.h"
#include <stdalign.h>
static int opened,connected,sent,received,closed,errors,initialized;static int64_t ticks;
static void copy(uint8_t *d,const uint8_t *s,int n){for(int i=0;i<n;i++)d[i]=s[i];}
static int open_socket(int f,int t,int p,uintptr_t *h){if(opened || f!=2 || t!=1 || p!=6)errors++;opened=1;*h=1;return 0;}
static int close_socket(uintptr_t h){if(h!=1 || !opened)errors++;opened=0;closed++;return 0;}
static int connect_socket(uintptr_t h,const uint8_t *a,int f,uint32_t scope,int port){if(h!=1 || !opened || f!=2 || scope || port!=80 || a[0]!=192 || a[3]!=20)errors++;connected++;return 0;}
static int send_socket(uintptr_t h,const uint8_t *b,int n,int flags,int timeout){(void)timeout;const char request[]="GET / HTTP/1.0\r\n\r\n";if(h!=1 || !connected || flags || n!=(int)sizeof(request)-1)errors++;else for(int i=0;i<n;i++)if(b[i]!=(uint8_t)request[i])errors++;sent++;return n;}
static int receive_socket(uintptr_t h,uint8_t *b,int n,int flags,int timeout){(void)timeout;const char response[]="HTTP/1.0 200 OK\r\nContent-Length: 2\r\n\r\nOK";int size=(int)sizeof(response)-1;if(h!=1 || !sent || n!=1024 || flags || size!=40)errors++;copy(b,(const uint8_t*)response,size);received++;return size;}
static int bind_socket(uintptr_t h,const uint8_t *a,int f,uint32_t s,int p){(void)h;(void)a;(void)f;(void)s;(void)p;errors++;return -6;}
static int send_to(uintptr_t h,const uint8_t *b,int n,int fl,const uint8_t *a,int f,uint32_t s,int p,int t){(void)h;(void)b;(void)n;(void)fl;(void)a;(void)f;(void)s;(void)p;(void)t;errors++;return -6;}
static int receive_from(uintptr_t h,uint8_t *b,int n,int fl,uint8_t *a,int *f,uint32_t *s,int *p,int t){(void)h;(void)b;(void)n;(void)fl;(void)a;(void)f;(void)s;(void)p;(void)t;errors++;return -6;}
static int endpoint(uintptr_t h,int r,uint8_t *a,int *f,uint32_t *s,int *p){(void)h;(void)r;(void)a;(void)f;(void)s;(void)p;errors++;return -6;}
static int available(uintptr_t h){(void)h;return 0;}
static int shutdown_socket(uintptr_t h,int how){(void)h;(void)how;return 0;}
static int lookup(const char *name,HexResolvedAddress *out,int capacity){const char expected[]="httpbin.org";for(unsigned i=0;i<sizeof(expected);i++)if(name[i]!=expected[i]){errors++;return -11001;}if(capacity<1)return -10014;out[0]=(HexResolvedAddress){.family=2,.address={192,0,2,20}};return 1;}
static int count(void){return 1;}
static int read_info(int i,HexNetifInfo *out){if(i!=0)errors++;*out=(HexNetifInfo){
#ifdef CLIENT_WIFI_MODEL
.type=71,
#else
.type=6,
#endif
.flags=7,.address={192,0,2,10}};return 0;}
int64_t hex_clock_ticks(void){return ticks;}
int32_t hex_thread_sleep_ms(int32_t ms){if(ms<0)return -1;ticks+=(int64_t)ms*10000;return 0;}
int32_t hex_gpio_irq_poll_timed(int32_t *p,int32_t *e,int32_t *g,int64_t *t){(void)p;(void)e;(void)g;(void)t;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}
int32_t hex_gpio_count(void){return 48;}
int32_t hex_gpio_close(int32_t p){(void)p;return -1;}
#ifdef CLIENT_WIFI_MODEL
#include "nilframework_wifi.h"
static int wifi_count(void){return 1;}
static int wifi_index(int i){if(i)errors++;return 0;}
static int wifi_connect(int i,const uint8_t *s,int sn,const uint8_t *p,int pn,int r){(void)i;(void)s;(void)sn;(void)p;(void)pn;(void)r;errors++;return -6;}
static int wifi_simple(int i){(void)i;errors++;return -6;}
static int wifi_read(int i,HexWifiNetwork *r,int n){(void)i;(void)r;(void)n;errors++;return -6;}
#endif
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[131072];
void abort(void){__builtin_trap();}
int run_client(void){if(!initialized){HexSocketOps ops={open_socket,close_socket,bind_socket,connect_socket,send_socket,receive_socket,send_to,receive_from,endpoint,available,shutdown_socket};HexDnsOps dns={lookup};HexNetifOps netif={count,read_info,0};if(hex_sockets_init(1,&ops) || hex_dns_init(1,&dns) || hex_netif_init(1,&netif))return 1;
#ifdef CLIENT_WIFI_MODEL
 HexWifiOps wifi={wifi_count,wifi_index,wifi_connect,wifi_simple,wifi_simple,wifi_simple,wifi_read,wifi_simple,0};if(hex_wifi_init(1,&wifi))return 1;
#endif
 initialized=1;}
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0,baseline_objects=0,baseline_literals=0;
#ifdef CLIENT_WIFI_MODEL
 const int iterations=8;
#else
 const int iterations=3;
#endif
 for(int i=0;i<iterations;i++){connected=sent=received=closed=errors=0;int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;if(opened || connected!=1 || sent!=1 || received!=1 || closed!=1 || errors)return 3;if(context.roots || context.value_roots || context.handles || context.eh_frames)return 4;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK)return 5;if(i && (stats.objects!=baseline_objects || stats.literal_objects!=baseline_literals))return 6;
#ifdef CLIENT_WIFI_MODEL
  /* First disposal changes allocator placement without retaining extra objects.
     Require a stable payload after that transition over six more entries. */
  if(i>1 && baseline!=stats.allocated_payload_bytes)return 6;
#else
  if(i && baseline!=stats.allocated_payload_bytes)return 6;
#endif
baseline=stats.allocated_payload_bytes;baseline_objects=stats.objects;baseline_literals=stats.literal_objects;}
 context.statics=0;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 7;return 0;
}
