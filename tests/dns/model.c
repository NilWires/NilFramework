#define _POSIX_C_SOURCE 200809L
#include "nilframework_dns.h"
#include "nilframework_runtime.h"
#include <sys/time.h>
#include "lwip/netdb.h"
#include "lwip/dns.h"
#include "lwip/tcpip.h"
#include "lwip/sys.h"
#include <stdalign.h>
typedef union {struct sockaddr_in v4;struct sockaddr_in6 v6;} Address;
static struct addrinfo nodes[10];static Address addresses[10];static int calls,active,errors,initialized;
static int equal(const char *a,const char *b){while(*a && *a==*b){a++;b++;}return *a==*b;}
/* The resolver behind the lookup that does not wait. Nothing answers by itself: the stack's
   thread "runs" for one step whenever the adapter sleeps, and whenever a waiting lookup is made.
   A step runs the function posted to the stack, or answers the oldest open question. */
static tcpip_callback_fn posted;static void *posted_argument;
static struct {dns_found_callback found;void *argument;int ipv6,kind;} open_questions[4];
static int questions,open_count,post_fails;static u32_t now_ms;static int64_t clock_ticks;
enum {HOST_BOTH,HOST_IPV4_ONLY,HOST_MISSING};
static void address_of(ip_addr_t *a,int ipv6){
 *a=(ip_addr_t){0};
 if(ipv6){a->type=IPADDR_TYPE_V6;uint8_t *p=(uint8_t*)&a->u_addr.ip6.addr;p[0]=0xfe;p[1]=0x80;p[15]=0x20;}
 else{a->type=IPADDR_TYPE_V4;uint8_t *p=(uint8_t*)&a->u_addr.ip4.addr;p[0]=192;p[2]=2;p[3]=20;}
}
static void stack_step(void){
 if(posted){tcpip_callback_fn f=posted;posted=NULL;f(posted_argument);return;}
 if(!open_count)return;
 dns_found_callback found=open_questions[0].found;void *argument=open_questions[0].argument;int ipv6=open_questions[0].ipv6,kind=open_questions[0].kind;
 for(int i=1;i<open_count;i++)open_questions[i-1]=open_questions[i];
 open_count--;
 ip_addr_t answer[DNS_MAX_HOST_IP];for(int i=0;i<DNS_MAX_HOST_IP;i++)answer[i]=(ip_addr_t){0};
 address_of(&answer[0],ipv6);
 found("",kind==HOST_MISSING || (kind==HOST_IPV4_ONLY && ipv6)?NULL:answer,argument);
 for(int i=0;i<DNS_MAX_HOST_IP;i++)((uint8_t*)&answer[i])[0]=0xbb;
}
err_t tcpip_callback(tcpip_callback_fn function,void *argument){if(post_fails || posted){if(posted)errors++;return ERR_MEM;}posted=function;posted_argument=argument;return ERR_OK;}
err_t dns_gethostbyname_addrtype_n(const char *host,ip_addr_t *address,u8_t count,dns_found_callback found,void *argument,u8_t type){
 questions++;
 if(!address || count!=DNS_MAX_HOST_IP || !found || (type!=LWIP_DNS_ADDRTYPE_IPV4 && type!=LWIP_DNS_ADDRTYPE_IPV6)){errors++;return ERR_ARG;}
 int ipv6=type==LWIP_DNS_ADDRTYPE_IPV6;
 if(equal(host,"cached.test")){address_of(address,ipv6);return ERR_OK;}
 if(equal(host,"failure.test"))return ipv6?ERR_VAL:ERR_MEM;
 if(open_count==4){errors++;return ERR_MEM;}
 open_questions[open_count].found=found;open_questions[open_count].argument=argument;open_questions[open_count].ipv6=ipv6;
 open_questions[open_count++].kind=equal(host,"missing.test")?HOST_MISSING:equal(host,"ipv4.test")?HOST_IPV4_ONLY:HOST_BOTH;
 return ERR_INPROGRESS;
}
u32_t sys_now(void){return now_ms;}
void sys_msleep(u32_t ms){now_ms+=ms;stack_step();}
int dns_model_state(int field){return field==0?calls:field==1?active:field==2?questions:open_count;}
void dns_model_post_fails(int on){post_fails=on;}
/* What the scheduler needs: a clock that moves, and no GPIO events. */
int64_t hex_clock_ticks(void){return clock_ticks+=10000;}
int32_t hex_gpio_irq_poll_timed(int32_t *pin,int32_t *edge,int32_t *generation,int64_t *time){(void)pin;(void)edge;(void)generation;(void)time;return 0;}
int32_t hex_gpio_irq_dropped(void){return 0;}int32_t hex_gpio_count(void){return 48;}int32_t hex_gpio_close(int32_t pin){(void)pin;return -1;}
int lwip_getaddrinfo(const char *host,const char *service,const struct addrinfo *hints,struct addrinfo **result){
 stack_step();calls++;*result=NULL;if(active || service || !hints || hints->ai_family!=AF_UNSPEC || hints->ai_socktype!=SOCK_STREAM){errors++;return EAI_FAIL;}
 if(equal(host,"missing.test"))return EAI_NONAME;
 int count=equal(host,"many.test")?10:2;
 for(int i=0;i<count;i++){nodes[i]=(struct addrinfo){0};addresses[i]=(Address){0};if(i%2==0){nodes[i].ai_family=AF_INET;nodes[i].ai_addrlen=sizeof(struct sockaddr_in);addresses[i].v4.sin_family=AF_INET;uint8_t *p=(uint8_t*)&addresses[i].v4.sin_addr;p[0]=192;p[2]=2;p[3]=20;}else{nodes[i].ai_family=AF_INET6;nodes[i].ai_addrlen=sizeof(struct sockaddr_in6);addresses[i].v6.sin6_family=AF_INET6;addresses[i].v6.sin6_scope_id=9;uint8_t *p=(uint8_t*)&addresses[i].v6.sin6_addr;p[0]=0xfe;p[1]=0x80;p[15]=0x20;}
  nodes[i].ai_addr=(struct sockaddr*)&addresses[i];nodes[i].ai_next=i+1<count?&nodes[i+1]:NULL;
 }
 active=1;*result=nodes;
 if(equal(host,"malformed.test"))for(int i=0;i<count;i++)nodes[i].ai_addrlen=2;
 if(equal(host,"failure.test"))return EAI_MEMORY;
 return 0;
}
void lwip_freeaddrinfo(struct addrinfo *value){if(!active || value!=nodes)errors++;active=0;for(unsigned i=0;i<sizeof(addresses);i++)((uint8_t*)addresses)[i]=0xbb;}
extern int32_t ha_entry(HaContext*);static HaContext context;alignas(max_align_t)static uint8_t arena[65536];
void abort(void){__builtin_trap();}
int run_dns(void){
#ifndef DNS_MODEL_UNAVAILABLE
 if(!initialized){if(hex_esp32_dns_init()<0)return 1;initialized=1;}
#else
 (void)initialized;
#endif
 if(ha_context_init(&context,arena,sizeof(arena))!=HA_OK)return 2;context.stress_gc=1;size_t baseline=0;
 for(int i=0;i<3;i++){int n=ha_entry(&context);if(n!=255 || context.pending_exception)return 1000+n;
  if(active || errors || posted || open_count || context.roots || context.value_roots || context.handles || context.eh_frames)return 3;
  if(ha_collect(&context)!=HA_OK)return 4;HaHeapStats stats;if(ha_heap_stats(&context,&stats)!=HA_OK)return 5;if(i && baseline!=stats.allocated_payload_bytes)return 6;baseline=stats.allocated_payload_bytes;
 }context.statics=NULL;HaHeapStats stats;if(ha_collect(&context)!=HA_OK || ha_heap_stats(&context,&stats)!=HA_OK || stats.objects!=stats.literal_objects)return 7;return 0;
}
