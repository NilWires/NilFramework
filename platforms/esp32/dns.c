#define _POSIX_C_SOURCE 200809L
#include "nilframework_dns.h"
#include <sys/time.h>
#include "lwip/netdb.h"
#include "lwip/dns.h"
#include "lwip/tcpip.h"
#include "lwip/sys.h"
#include <stdatomic.h>
#include <string.h>
#if LWIP_DNS && LWIP_SOCKET
static int lookup(const char *host,HexResolvedAddress *output,int capacity){
 struct addrinfo hints={0},*list=NULL;hints.ai_family=AF_UNSPEC;hints.ai_socktype=SOCK_STREAM;
 int error=getaddrinfo(host,NULL,&hints,&list);
 if(error!=0){if(list)freeaddrinfo(list);if(error==EAI_MEMORY)return -10055;if(error==EAI_FAMILY)return -10047;return error==EAI_NONAME?-11001:-11003;}
 int count=0,visited=0;
 for(struct addrinfo *p=list;p && count<capacity && visited++<32;p=p->ai_next){
  if(!p->ai_addr)continue;HexResolvedAddress address={0};
#if LWIP_IPV4
  if(p->ai_family==AF_INET && p->ai_addrlen>=sizeof(struct sockaddr_in)){const struct sockaddr_in *a=(const struct sockaddr_in*)p->ai_addr;address.family=2;memcpy(address.address,&a->sin_addr,4);}
  else
#endif
#if LWIP_IPV6
  if(p->ai_family==AF_INET6 && p->ai_addrlen>=sizeof(struct sockaddr_in6)){const struct sockaddr_in6 *a=(const struct sockaddr_in6*)p->ai_addr;address.family=23;address.scope=a->sin6_scope_id;memcpy(address.address,&a->sin6_addr,16);}
  else
#endif
  continue;
  output[count++]=address;
 }
 if(list)freeaddrinfo(list);return count?count:-11001;
}
/* The lookup that does not wait. The resolver of the stack is asked on the stack's own thread,
   once for IPv4 and once for IPv6 addresses, and it answers there; the managed context only
   reads `state`. Everything else below is touched by the stack's thread alone while a lookup
   runs, and by the managed context alone otherwise. A lookup nobody polls any more stays
   RUNNING until the resolver has answered both questions, and its answer is then dropped. */
enum {DNS_IDLE,DNS_RUNNING,DNS_DONE};
static atomic_int state;
static char asked[254];
static ip_addr_t found[2][DNS_MAX_HOST_IP];
static int outcome[2],waiting;
static void answered(int index,const ip_addr_t *addresses,int error){
 if(addresses && addresses!=found[index])for(int i=0;i<DNS_MAX_HOST_IP;i++)found[index][i]=addresses[i];
 outcome[index]=addresses?0:error;
 if(--waiting==0)atomic_store(&state,DNS_DONE);
}
static void found_ipv4(const char *name,const ip_addr_t *addresses,void *unused){(void)name;(void)unused;answered(0,addresses,-11003);}
static void found_ipv6(const char *name,const ip_addr_t *addresses,void *unused){(void)name;(void)unused;answered(1,addresses,-11003);}
static void ask(void *unused){
 (void)unused;waiting=2;memset(found,0,sizeof found);
 for(int index=0;index<2;index++){
  err_t e=dns_gethostbyname_addrtype_n(asked,found[index],DNS_MAX_HOST_IP,index?found_ipv6:found_ipv4,NULL,index?LWIP_DNS_ADDRTYPE_IPV6:LWIP_DNS_ADDRTYPE_IPV4);
  if(e==ERR_OK)answered(index,found[index],0);
  else if(e!=ERR_INPROGRESS)answered(index,NULL,e==ERR_MEM?-10055:-11003);
 }
}
static int begin_lookup(const char *host){
 if(atomic_load(&state)==DNS_RUNNING)return -6;
 size_t length=0;while(host[length])if(++length>=sizeof asked)return -10022;
 memcpy(asked,host,length+1);atomic_store(&state,DNS_RUNNING);
 if(tcpip_callback(ask,NULL)!=ERR_OK){atomic_store(&state,DNS_IDLE);return -10055;}
 return 0;
}
static int poll_lookup(HexResolvedAddress *output,int capacity,int wait_ms){
 for(u32_t start=sys_now();atomic_load(&state)==DNS_RUNNING;sys_msleep(1))if(sys_now()-start>=(u32_t)wait_ms)return -10035;
 if(atomic_load(&state)!=DNS_DONE)return -10022;
 int count=0;
 for(int index=0;index<2;index++)for(int i=0;i<DNS_MAX_HOST_IP && !outcome[index] && count<capacity;i++){
  const ip_addr_t *a=&found[index][i];if(ip_addr_isany(a))continue;HexResolvedAddress address={0};
#if LWIP_IPV4
  if(IP_IS_V4(a)){address.family=2;memcpy(address.address,ip_2_ip4(a),4);}
  else
#endif
#if LWIP_IPV6
  if(IP_IS_V6(a)){address.family=23;memcpy(address.address,ip_2_ip6(a),16);}
  else
#endif
  continue;
  output[count++]=address;
 }
 atomic_store(&state,DNS_IDLE);
 if(count)return count;
 return outcome[0]==-10055 || outcome[1]==-10055?-10055:-11003;
}
int hex_esp32_dns_init(void){const HexDnsOps ops={lookup};const HexDnsAsyncOps async={begin_lookup,poll_lookup};int result=hex_dns_init(1,&ops);return result?result:hex_dns_async_init(1,&async);}
#else
int hex_esp32_dns_init(void){return -6;}
#endif
